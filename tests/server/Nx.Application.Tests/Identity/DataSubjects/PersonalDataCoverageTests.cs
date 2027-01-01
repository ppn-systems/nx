// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Application.Tests.Identity.DataSubjects;

/// <summary>
/// Owner decision D17: export and erasure cover personal data. Every table of the schema that may hold it has a row in
/// <see cref="PersonalDataRegister"/>, which says what erasure, export and retention do with it. Reads the schema snapshot,
/// so it needs no database. It sees a new table; it does not see a new column of a table that already has a row.
/// </summary>
public sealed partial class PersonalDataCoverageTests
{
    private const string Remedy =
        "Add or correct its row in PersonalDataRegister: for erasure, export and retention name a statement of "
        + "DataSubjectSql.Erasure/Export, RetentionSql or a store that reaches the table, or write why none is needed, and say "
        + "what is done with the data in docs/pdp-compliance.md. A gap that stays is open, with the number of its issue.";

    [Fact]
    public void Every_table_that_may_hold_personal_data_has_a_complete_row()
    {
        List<string> problems = Check(Catalog(), PersonalDataRegister.Rows);

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void A_missing_row_fails_and_says_what_to_do()
    {
        List<string> problems = Check(Catalog(), [.. PersonalDataRegister.Rows.Where(r => r.Table != "message_hidden")]);

        string problem = Assert.Single(problems);
        Assert.StartsWith("message_hidden (member_id) has no row.", problem, StringComparison.Ordinal);
        Assert.EndsWith(Remedy, problem, StringComparison.Ordinal);
        Assert.Contains("DataSubjectSql.Erasure/Export", problem, StringComparison.Ordinal);
        Assert.Contains("RetentionSql", problem, StringComparison.Ordinal);
        Assert.Contains("docs/pdp-compliance.md", problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("member_id uuid", "member_id")]
    [InlineData("contact_id uuid", "contact_id")]
    [InlineData("approved_by uuid", "approved_by")]
    [InlineData("watcher_member_ids uuid[]", "watcher_member_ids")]
    [InlineData("sender_provider_user_id text", "sender_provider_user_id")]
    [InlineData("phone_digits bigint", "phone_digits")]
    [InlineData("remark text", "remark")]
    public void A_new_table_with_such_a_column_fails(string column, string name)
    {
        string catalog = Catalog() + $"\ncolumn | probe_table.{column} notnull=true gen= ident= default= collation=-";

        string problem = Assert.Single(Check(catalog, PersonalDataRegister.Rows));

        Assert.Equal($"probe_table ({name}) has no row. {Remedy}", problem);
    }

    [Theory]
    [InlineData("member")]
    [InlineData("omni_contact")]
    [InlineData("staff_record")]
    public void A_new_table_that_refers_to_a_person_under_another_name_fails(string referenced)
    {
        string catalog = Catalog()
            + "\ncolumn | probe_table.owner uuid notnull=true gen= ident= default= collation=-"
            + $"\nconstraint | probe_table probe_fkey FOREIGN KEY (organization_id, owner) REFERENCES {referenced}(organization_id, id)";

        Assert.Equal($"probe_table (owner) has no row. {Remedy}", Assert.Single(Check(catalog, PersonalDataRegister.Rows)));
    }

    [Fact]
    public void A_row_that_proves_nothing_fails()
    {
        const string catalog = "column | probe_table.member_id uuid notnull=true gen= ident= default= collation=-";
        RegisterRow row = new(
            "probe_table",
            new RegisterCell([new RegisteredStatement("ProbeSql.Other", "DELETE FROM probe_table_2;")]),
            new RegisterCell([]),
            new RegisterCell([], OpenIssue: 0));

        List<string> problems = Check(catalog, [row, row, row with { Table = "gone_table" }]);

        Assert.Contains($"probe_table: erase names ProbeSql.Other, which does not mention the table. {Remedy}", problems);
        Assert.Contains($"probe_table: export has no statement, reason or issue. {Remedy}", problems);
        Assert.Contains($"probe_table: retention is open without an issue number. {Remedy}", problems);
        Assert.Contains($"probe_table: retention is open without saying what is missing. {Remedy}", problems);
        Assert.Contains($"probe_table has more than one row. {Remedy}", problems);
        Assert.Contains($"gone_table has a row and is no table of the schema. {Remedy}", problems);
    }

    // The snapshot is what SchemaCatalogSnapshotTests holds equal to the migrated database.
    private static string Catalog()
    {
        using Stream stream = typeof(PersonalDataCoverageTests).Assembly.GetManifestResourceStream("schema-catalog.txt")!;
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }

    private static List<string> Check(string catalog, IReadOnlyList<RegisterRow> rows)
    {
        List<(string Table, string Column, string Type)> columns =
            [.. Column().Matches(catalog).Select(m => (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value))];
        HashSet<(string, string)> references =
            [.. Reference().Matches(catalog).Select(m => (m.Groups[1].Value, m.Groups[2].Value.Split(", ")[^1]))];
        HashSet<string> tables = [.. columns.Select(c => c.Table)];
        HashSet<string> registered = [.. rows.Select(r => r.Table)];

        List<string> problems = [];
        foreach (IGrouping<string, string> table in columns
            .Where(c => PersonName().IsMatch(c.Column) || c.Type is "text" or "text[]" or "jsonb" or "bytea" || references.Contains((c.Table, c.Column)))
            .GroupBy(c => c.Table, c => c.Column)
            .Where(g => !registered.Contains(g.Key)))
        {
            problems.Add($"{table.Key} ({string.Join(", ", table)}) has no row. {Remedy}");
        }

        foreach (IGrouping<string, RegisterRow> group in rows.GroupBy(r => r.Table))
        {
            if (group.Count() > 1)
            {
                problems.Add($"{group.Key} has more than one row. {Remedy}");
            }

            if (!tables.Contains(group.Key))
            {
                problems.Add($"{group.Key} has a row and is no table of the schema. {Remedy}");
            }
        }

        foreach (RegisterRow row in rows)
        {
            Regex mention = new($@"\b{Regex.Escape(row.Table)}\b");
            foreach ((string what, RegisterCell cell) in new[] { ("erase", row.Erase), ("export", row.Export), ("retention", row.Retention) })
            {
                if (cell.Statements.Count == 0 && string.IsNullOrWhiteSpace(cell.Reason) && cell.OpenIssue is null)
                {
                    problems.Add($"{row.Table}: {what} has no statement, reason or issue. {Remedy}");
                }

                if (cell.OpenIssue is <= 0)
                {
                    problems.Add($"{row.Table}: {what} is open without an issue number. {Remedy}");
                }

                if (cell.OpenIssue is not null && string.IsNullOrWhiteSpace(cell.Missing))
                {
                    problems.Add($"{row.Table}: {what} is open without saying what is missing. {Remedy}");
                }

                foreach (RegisteredStatement statement in cell.Statements.Where(s => !mention.IsMatch(s.Sql)))
                {
                    problems.Add($"{row.Table}: {what} names {statement.Name}, which does not mention the table. {Remedy}");
                }
            }
        }

        return problems;
    }

    [GeneratedRegex(@"^column \| (\w+)\.(\w+) (.+?) notnull=", RegexOptions.Multiline)]
    private static partial Regex Column();

    [GeneratedRegex(@"^constraint \| (\w+) \S+ FOREIGN KEY \(([^)]*)\) REFERENCES (?:member|omni_contact|staff_record)\(", RegexOptions.Multiline)]
    private static partial Regex Reference();

    // A member, contact or provider-user column, by its name.
    [GeneratedRegex("(^|_)member_ids?$|_by$|(^|_)contact_id$|provider_user|_uid$|phone")]
    private static partial Regex PersonName();
}
