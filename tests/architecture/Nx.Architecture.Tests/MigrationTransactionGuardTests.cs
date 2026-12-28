// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// The migration runner puts each script into one transaction with its lock timeout and its record. A script that
/// begins or ends a transaction itself loses both.
/// </summary>
public sealed partial class MigrationTransactionGuardTests
{
    // Comments, quoted text and dollar-quoted bodies, in one pass so that the first to open wins.
    [GeneratedRegex(@"--[^\n]*|/\*[\s\S]*?\*/|'(?:[^']|'')*'|""(?:[^""]|"""")*""|(\$(?:[A-Za-z_]\w*)?\$)[\s\S]*?\1")]
    private static partial Regex Hidden();

    // A function body written in SQL itself: its BEGIN and END are not those of a transaction.
    [GeneratedRegex(@"\bBEGIN\s+ATOMIC\b(?:\bCASE\b[\s\S]*?\bEND\b|(?!\bEND\b)[\s\S])*\bEND\b", RegexOptions.IgnoreCase)]
    private static partial Regex AtomicBody();

    [GeneratedRegex(@"(?:^|;)\s*(BEGIN|COMMIT|ROLLBACK|END|ABORT|START\s+TRANSACTION)\b", RegexOptions.IgnoreCase)]
    private static partial Regex TransactionStatement();

    [Fact]
    public void MigrationScripts_DoNotBeginOrEndATransaction()
    {
        string directory = Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Migrations", "Scripts");
        string[] scripts = Directory.GetFiles(directory, "*.sql");
        Assert.NotEmpty(scripts);

        List<string> offenders =
        [
            .. scripts.SelectMany(static path => Statements(File.ReadAllText(path))
                .Select(statement => $"{Path.GetFileName(path)}: {statement}")),
        ];

        Assert.True(
            offenders.Count == 0,
            "Remove the transaction statement; the runner already runs each script in one transaction: " + string.Join(", ", offenders));
    }

    [Theory]
    [InlineData("BEGIN; ALTER TABLE a ADD b int;", "BEGIN")]
    [InlineData("INSERT INTO a VALUES (1);\n  commit ;", "commit")]
    [InlineData("-- why\nrollback;", "rollback")]
    [InlineData("SELECT 1; /* a */ END;", "END")]
    [InlineData("SELECT 1; START TRANSACTION;", "START TRANSACTION")]
    [InlineData("SELECT 'it''s'; COMMIT;", "COMMIT")]
    public void Statements_FindsATransactionStatement(string sql, string expected)
        => Assert.Equal([expected], Statements(sql));

    [Theory]
    [InlineData("CREATE FUNCTION f() RETURNS void LANGUAGE plpgsql AS $$ BEGIN NULL; END; $$;")]
    [InlineData("DO $body$ BEGIN; COMMIT; END $body$;")]
    [InlineData("CREATE FUNCTION f() RETURNS int BEGIN ATOMIC SELECT CASE WHEN true THEN 1 END; SELECT 2; END;")]
    [InlineData("-- BEGIN; COMMIT;\n/* ; ROLLBACK; */ SELECT ';COMMIT;', \"a;end\" FROM t;")]
    public void Statements_LeavesBodiesCommentsAndTextAlone(string sql)
        => Assert.Empty(Statements(sql));

    private static IEnumerable<string> Statements(string sql)
    {
        string bare = AtomicBody().Replace(Hidden().Replace(sql, " "), " ");
        return TransactionStatement().Matches(bare).Select(static match => match.Groups[1].Value);
    }
}
