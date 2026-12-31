// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Nx.Application.Tests.Persistence;

/// <summary>DB-free checks of the SQL smoke catalog (runs on every CI leg).</summary>
public sealed class SqlSmokeCatalogTests
{
    private static string DeclaringType(string name) => name[..name.IndexOf('.', StringComparison.Ordinal)];

    [Fact]
    public void Load_EveryPrivateFieldIsAFragmentContainedInASiblingStatement()
    {
        IReadOnlyList<SqlEntry> all = SqlSmokeCatalog.Load();
        List<string> orphans = [];
        foreach (SqlEntry fragment in all.Where(static e => e.IsFragment && !SqlSmokeCatalog.IsColumnListClass(DeclaringType(e.Name))))
        {
            string owner = DeclaringType(fragment.Name);
            bool used = all.Any(e => !e.IsFragment
                && string.Equals(DeclaringType(e.Name), owner, StringComparison.Ordinal)
                && e.Sql.Contains(fragment.Sql, StringComparison.Ordinal));
            if (!used)
            {
                orphans.Add(fragment.Name);
            }
        }

        Assert.True(orphans.Count == 0, "Fragments not contained in any sibling statement: " + string.Join(", ", orphans));
    }

    [Fact]
    public void Load_EverySharedColumnListIsAFragmentContainedInAStatement()
    {
        IReadOnlyList<SqlEntry> all = SqlSmokeCatalog.Load();
        SqlEntry[] lists = [.. all.Where(static e => SqlSmokeCatalog.IsColumnListClass(DeclaringType(e.Name)))];

        // No tenant guard or prepare smoke test reads these classes, so a whole statement must not live in one.
        string[] offenders =
        [
            .. lists
                .Where(list => SqlSmokeCatalog.StatementKeywords.Contains(SqlSmokeCatalog.FirstKeyword(list.Sql), StringComparer.Ordinal)
                    || !all.Any(e => !e.IsFragment
                        && DeclaringType(e.Name).EndsWith("Sql", StringComparison.Ordinal)
                        && e.Sql.Contains(list.Sql, StringComparison.Ordinal)))
                .Select(static list => list.Name),
        ];

        Assert.NotEmpty(lists);
        Assert.True(offenders.Length == 0, "Not a column list used by a *Sql statement: " + string.Join(", ", offenders));
    }

    [Fact]
    public void Load_EveryStatementStartsWithAStatementKeyword()
    {
        string[] offenders =
        [
            .. SqlSmokeCatalog.Load()
                .Where(static e => !e.IsFragment && !SqlSmokeCatalog.NotPreparedAllowlist.ContainsKey(e.Name))
                .Where(static e => !SqlSmokeCatalog.StatementKeywords.Contains(SqlSmokeCatalog.FirstKeyword(e.Sql), StringComparer.Ordinal))
                .Select(static e => e.Name),
        ];

        Assert.True(
            offenders.Length == 0,
            "Not a statement: " + string.Join(", ", offenders) + " - make it private if it is a fragment, or add a reasoned NotPreparedAllowlist entry.");
    }

    [Fact]
    public void Load_ReturnsExpectedMagnitude()
    {
        IReadOnlyList<SqlEntry> all = SqlSmokeCatalog.Load();
        int statements = all.Count(static e => !e.IsFragment);
        int fragments = all.Count(static e => e.IsFragment);
        int inline = all.Count(static e => e.Name.StartsWith("PostgresAdvisoryLockSession.", StringComparison.Ordinal)
            || e.Name.StartsWith("PostgresRuntimeRoleGuard.", StringComparison.Ordinal));

        Assert.True(statements >= 250, $"statements={statements}");
        Assert.True(fragments >= 10, $"fragments={fragments}");
        Assert.Equal(3, inline);
    }

    [Fact]
    public void NotPreparedAllowlist_EveryEntryExistsAndCarriesAReason()
    {
        HashSet<string> statements = SqlSmokeCatalog.Load().Where(static e => !e.IsFragment).Select(static e => e.Name).ToHashSet(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> item in SqlSmokeCatalog.NotPreparedAllowlist)
        {
            Assert.True(statements.Contains(item.Key), "allowlisted constant no longer exists: " + item.Key);
            Assert.False(string.IsNullOrWhiteSpace(item.Value), "allowlist entry without reason: " + item.Key);
        }
    }

    [Fact]
    public void ExplicitParameterTypes_EveryEntryExistsWithExactArity()
    {
        Dictionary<string, SqlEntry> statements = SqlSmokeCatalog.Load().Where(static e => !e.IsFragment).ToDictionary(static e => e.Name, StringComparer.Ordinal);
        foreach (KeyValuePair<string, string[]> item in SqlSmokeCatalog.ExplicitParameterTypes)
        {
            Assert.True(statements.TryGetValue(item.Key, out SqlEntry entry), "override for a constant that no longer exists: " + item.Key);
            Assert.False(SqlSmokeCatalog.NotPreparedAllowlist.ContainsKey(item.Key), "override also allowlisted: " + item.Key);
            Assert.Equal(SqlSmokeCatalog.MaxParameter(entry.Sql), item.Value.Length);
        }
    }

    [Fact]
    public void Split_SingleStatementWithTrailingSemicolon_IsOnePiece() => Assert.Single(SqlSmokeCatalog.Split("SELECT 1;"));

    [Fact]
    public void Split_TwoStatements_AreTwoPieces() => Assert.Equal(2, SqlSmokeCatalog.Split("SELECT 1; SELECT 2;").Count);

    [Fact]
    public void Split_SemicolonInsideStringLiteral_IsNotASplit() => Assert.Single(SqlSmokeCatalog.Split("SELECT '{\"a\":1};'::jsonb;"));

    [Fact]
    public void Split_SemicolonInsideDollarQuote_IsNotASplit() => Assert.Single(SqlSmokeCatalog.Split("SELECT $$a;b$$;"));

    [Fact]
    public void Split_SemicolonInsideLineComment_IsNotASplit() => Assert.Single(SqlSmokeCatalog.Split("-- it's; fine\nSELECT 1"));

    [Fact]
    public void MaxParameter_IgnoresCommentsAndFindsHighest() => Assert.Equal(10, SqlSmokeCatalog.MaxParameter("SELECT $2, $10 /* $99 ; */"));

    [Fact]
    public void MaxParameter_NoParameters_IsZero() => Assert.Equal(0, SqlSmokeCatalog.MaxParameter("SELECT 1"));

    [Fact]
    public void FirstKeyword_SkipsCommentsAndWhitespace() => Assert.Equal("WITH", SqlSmokeCatalog.FirstKeyword("  -- c\n  with x as (select 1) select 1"));
}
