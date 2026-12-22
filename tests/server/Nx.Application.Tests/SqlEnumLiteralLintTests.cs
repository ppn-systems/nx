// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>
/// Fails when a SQL constant (read from the raw-string source, see the test) compares or assigns a bare integer to an enum-valued column (use a
/// <c>SqlEnumValues</c> fragment instead). Single-row <c>INSERT ... VALUES</c> is covered; <c>INSERT ... SELECT</c>
/// shapes (the reaction job insert in <c>MessageActionSql</c>) are not and rely on review.
/// </summary>
public sealed partial class SqlEnumLiteralLintTests
{
    // Key "Type.Field", value: mandatory reason the bare literal is intentional.
    private static readonly Dictionary<string, string> s_allowlist = new(StringComparer.Ordinal);

    private const string Columns =
        "status|state|kind|role|mode|visibility|purpose|scope|direction|delivery_state|phone_source|post_policy|reaction|channel_kind";

    private static readonly HashSet<string> s_columnSet = new(Columns.Split('|'), StringComparer.Ordinal);

    [GeneratedRegex(@"'(?:[^']|'')*'")]
    private static partial Regex StringLiteralRegex();

    [GeneratedRegex(@"\b(?:[a-z_]+\.)?(?:" + Columns + @")\s*(?:<>|!=|<=|>=|<|>|=)\s*\d")]
    private static partial Regex CompareRegex();

    [GeneratedRegex(@"\b(?:" + Columns + @")\s+(?:NOT\s+)?IN\s*\(\s*\d", RegexOptions.IgnoreCase)]
    private static partial Regex InListRegex();

    [GeneratedRegex(@"\b(?:" + Columns + @")\s*,\s*\d+\s*\)\s*=\s*\d")]
    private static partial Regex CoalesceRegex();

    // The "(\$3::smallint = 0 OR a.action = \$3)" audit-action "all" switch is not an enum column.
    [GeneratedRegex(@"\$\d+::smallint\s*=\s*\d(?!\s+OR\s+(?:[a-z_]+\.)?action\b)")]
    private static partial Regex SmallintParamRegex();

    [GeneratedRegex(@"\b(?:" + Columns + @")\s*=\s*CASE\b[^;]*?\b(?:THEN|ELSE)\s+\d", RegexOptions.IgnoreCase)]
    private static partial Regex CaseRegex();

    [GeneratedRegex(@"INSERT\s+INTO\s+\w+\s*\(([^)]*)\)\s*VALUES\s*\(", RegexOptions.IgnoreCase)]
    private static partial Regex InsertValuesRegex();

    [GeneratedRegex(@"\b(?:" + Columns + @")\s*=\s*ANY\s*\(\s*ARRAY\s*\[\s*\d", RegexOptions.IgnoreCase)]
    private static partial Regex AnyArrayRegex();

    [GeneratedRegex(@"\bCASE\s+(?:[a-z_]+\.)?(?:" + Columns + @")\s+WHEN\s+\d", RegexOptions.IgnoreCase)]
    private static partial Regex CaseWhenRegex();

    // A raw-string constant opener: optional $ prefix, then """ at the end of the line (the body follows).
    [GeneratedRegex("(?:=\\s*|^\\s*)\\$*\"\"\"\\s*$")]
    private static partial Regex RawStringOpenerRegex();

    [GeneratedRegex(@"^\d+$")]
    private static partial Regex BareIntegerRegex();

    [Fact]
    public void NoSqlConstant_ComparesOrAssignsABareIntegerToAnEnumColumn()
    {
        // The evaluated constants still contain the digits (the SQL text sent to PostgreSQL is unchanged), so the
        // lint reads the raw-string source: a fragment hole such as {MemberStatusActive} is not a digit.
        string persistence = Path.Combine(FindRepoRoot(), "server", "Nx.Infrastructure", "Persistence");
        int scanned = 0;
        List<string> violations = [];

        foreach (string file in Directory.EnumerateFiles(persistence, "*Sql*.cs", SearchOption.AllDirectories))
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!RawStringOpenerRegex().IsMatch(lines[i]))
                {
                    continue;
                }

                int end = i + 1;
                while (end < lines.Length && !lines[end].TrimStart().StartsWith("\"\"\"", StringComparison.Ordinal))
                {
                    end++;
                }

                string fullName = $"{Path.GetFileName(file)}:{i + 1}";
                string body = string.Join('\n', lines[(i + 1)..Math.Min(end, lines.Length)]);
                scanned++;
                if (s_allowlist.ContainsKey(fullName))
                {
                    continue;
                }

                foreach (string match in FindBareEnumLiterals(body))
                {
                    violations.Add($"{fullName}: {match}");
                }

                i = end;
            }
        }

        Assert.True(scanned >= 100, $"Only {scanned} SQL constants scanned.");
        Assert.True(
            violations.Count == 0,
            $"SQL constants with a bare integer against an enum column: {string.Join("; ", violations)}");
    }

    [Fact]
    public void Guard_DetectsBareLiteral_InSyntheticSql()
    {
        Assert.NotEmpty(FindBareEnumLiterals("SELECT 1 FROM member m WHERE m.status = 1"));
        Assert.NotEmpty(FindBareEnumLiterals("SELECT 1 FROM t WHERE kind IN (2, 3)"));
        Assert.NotEmpty(FindBareEnumLiterals("SELECT 1 FROM t WHERE COALESCE(rs.visibility, 1) = 1"));
        Assert.NotEmpty(FindBareEnumLiterals("SELECT 1 FROM t WHERE $6::smallint = 1"));
        Assert.NotEmpty(FindBareEnumLiterals("UPDATE t SET state = CASE WHEN x THEN 1 ELSE state END"));
        Assert.NotEmpty(FindBareEnumLiterals("INSERT INTO t (id, kind) VALUES ($1, 1)"));

        Assert.NotEmpty(FindBareEnumLiterals("INSERT INTO t (id, kind) VALUES ($1, 1) ON CONFLICT (id) DO UPDATE SET x = 1"));
        Assert.NotEmpty(FindBareEnumLiterals("INSERT INTO t (id, kind) VALUES ($1, 1) RETURNING id"));
        Assert.NotEmpty(FindBareEnumLiterals("SELECT 1 FROM t WHERE state >= 2"));
        Assert.NotEmpty(FindBareEnumLiterals("SELECT 1 FROM t WHERE state <= 2"));
        Assert.NotEmpty(FindBareEnumLiterals("SELECT 1 FROM t WHERE state < 2"));
        Assert.NotEmpty(FindBareEnumLiterals("SELECT 1 FROM t WHERE state > 2"));
        Assert.NotEmpty(FindBareEnumLiterals("SELECT 1 FROM t WHERE state <> 2"));
        Assert.NotEmpty(FindBareEnumLiterals("SELECT 1 FROM t WHERE state != 2"));
        Assert.NotEmpty(FindBareEnumLiterals("SELECT CASE state WHEN 1 THEN 'a' END FROM t"));
        Assert.NotEmpty(FindBareEnumLiterals("SELECT 1 FROM t WHERE kind = ANY(ARRAY[1,2])"));
        Assert.Empty(FindBareEnumLiterals("INSERT INTO t (id, kind) VALUES ($1, $2) ON CONFLICT (id) DO UPDATE SET x = 1"));
        Assert.Empty(FindBareEnumLiterals("SELECT 1"));
        Assert.Empty(FindBareEnumLiterals("WHERE ($3::smallint = 0 OR a.action = $3)"));
        Assert.Empty(FindBareEnumLiterals("SELECT id FROM t WHERE organization_id = $1 LIMIT 100"));
        Assert.Empty(FindBareEnumLiterals("UPDATE t SET x = 1 WHERE attempts >= 5"));
        Assert.Empty(FindBareEnumLiterals("SELECT 1 FROM t WHERE cardinality(a) = 0"));
        Assert.Empty(FindBareEnumLiterals("SELECT 1 FROM t WHERE status = $3"));
        Assert.Empty(FindBareEnumLiterals("UPDATE t SET attempts = attempts + 1"));
        Assert.Empty(FindBareEnumLiterals("SELECT 1 FROM t WHERE name = 'status = 1'"));
        Assert.Empty(FindBareEnumLiterals("INSERT INTO t (id, kind) VALUES ($1, $2)"));
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Nx.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root (Nx.sln) not found.");
    }

    private static List<string> FindBareEnumLiterals(string sql)
    {
        string text = StringLiteralRegex().Replace(sql, "''");
        List<string> found = [];

        foreach (Regex regex in new[] { CompareRegex(), InListRegex(), CoalesceRegex(), SmallintParamRegex(), CaseRegex(), AnyArrayRegex(), CaseWhenRegex() })
        {
            foreach (Match match in regex.Matches(text))
            {
                found.Add(match.Value);
            }
        }

        foreach (Match insert in InsertValuesRegex().Matches(text))
        {
            List<string> columns = SplitTopLevel(insert.Groups[1].Value);
            List<string> values = SplitTopLevel(FirstBalancedGroup(text, insert.Index + insert.Length));
            if (columns.Count != values.Count)
            {
                continue;
            }

            for (int i = 0; i < columns.Count; i++)
            {
                if (s_columnSet.Contains(columns[i]) && BareIntegerRegex().IsMatch(values[i]))
                {
                    found.Add($"{columns[i]} <- {values[i]}");
                }
            }
        }

        return found;
    }

    // Returns the text up to the parenthesis that closes the group opened just before <paramref name="start"/>.
    private static string FirstBalancedGroup(string text, int start)
    {
        int depth = 1;
        for (int i = start; i < text.Length; i++)
        {
            if (text[i] == '(')
            {
                depth++;
            }
            else if (text[i] == ')' && --depth == 0)
            {
                return text[start..i];
            }
        }

        return text[start..];
    }

    private static List<string> SplitTopLevel(string list)
    {
        List<string> parts = [];
        int depth = 0;
        int start = 0;
        for (int i = 0; i < list.Length; i++)
        {
            char c = list[i];
            if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth--;
            }
            else if (c == ',' && depth == 0)
            {
                parts.Add(list[start..i].Trim());
                start = i + 1;
            }
        }

        parts.Add(list[start..].Trim());
        return parts;
    }
}
