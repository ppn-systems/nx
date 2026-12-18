// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace Nx.Application.Tests;

/// <summary>
/// Sends every hand-written SQL constant to a real PostgreSQL 17 (PREPARE + EXPLAIN EXECUTE, never executed)
/// against the schema produced by the real migrations, as the container superuser.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlPrepareSmokeIntegrationTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private SendPathHarness? _harness;
    private NpgsqlConnection? _connection;

    public SqlPrepareSmokeIntegrationTests(ITestOutputHelper output) => _output = output;

    public async Task InitializeAsync()
    {
        _harness = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _connection = await _harness.Admin.OpenConnectionAsync().ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
        }

        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task AllHandWrittenSqlStatements_PrepareAndPlan_AgainstTheMigratedSchema()
    {
        IReadOnlyList<SqlEntry> all = SqlSmokeCatalog.Load();
        List<SqlEntry> statements = all
            .Where(static e => !e.IsFragment && !SqlSmokeCatalog.NotPreparedAllowlist.ContainsKey(e.Name))
            .ToList();
        int fragments = all.Count(static e => e.IsFragment);

        SmokeReport report = await SqlSmokeRunner.RunAsync(_connection!, statements, SqlSmokeCatalog.ExplicitParameterTypes, default).ConfigureAwait(false);

        string perClass = string.Join(
            " ",
            statements.GroupBy(static e => e.Name.Substring(0, e.Name.IndexOf('.', StringComparison.Ordinal)), StringComparer.Ordinal)
                .OrderBy(static g => g.Key, StringComparer.Ordinal)
                .Select(static g => $"{g.Key}={g.Count()}"));
        string line = $"SQL-SMOKE: prepared={report.Prepared} planned={report.Planned} statements={statements.Count} inline=4 fragments={fragments} {perClass}";
        _output.WriteLine(line);
        _output.WriteLine(report.Format());
        WriteJobSummary(line);

        Assert.True(report.Failures.Count == 0, report.Format());
        Assert.True(report.Prepared >= 250, line);
        Assert.Equal(report.Prepared, report.Planned);
    }

    [Fact]
    public async Task Runner_ReportsEveryFailureInOneRun_WithSqlStateAndName()
    {
        List<SqlEntry> entries =
        [
            new("Synthetic.StaleColumn", "SELECT m.email FROM member m WHERE m.id = $1", false),
            new("Synthetic.NoSuchTable", "SELECT 1 FROM no_such_table", false),
            new("Synthetic.Syntax", "SELEC 1", false),
            new("Synthetic.BadConflictTarget", "INSERT INTO friendship (organization_id, member_low_id, member_high_id, created_at) VALUES ($1, $2, $3, $4) ON CONFLICT (organization_id, created_at) DO NOTHING", false),
            new("Synthetic.Untypable", "SELECT $1", false),
            new("Synthetic.Good", "SELECT 1 FROM member WHERE organization_id = $1", false),
        ];

        SmokeReport report = await SqlSmokeRunner.RunAsync(_connection!, entries, new Dictionary<string, string[]>(), default).ConfigureAwait(false);
        string text = report.Format();

        Assert.Equal(5, report.Failures.Count);
        SmokeFailure stale = Single(report, "Synthetic.StaleColumn", text);
        Assert.Equal(("DEFECT", "prepare", "42703"), (stale.Kind, stale.Phase, stale.SqlState));
        Assert.Contains("m.email", stale.Near, StringComparison.Ordinal);
        Assert.Equal("42P01", Single(report, "Synthetic.NoSuchTable", text).SqlState);
        Assert.Equal("42601", Single(report, "Synthetic.Syntax", text).SqlState);
        SmokeFailure conflict = Single(report, "Synthetic.BadConflictTarget", text);
        Assert.Equal(("DEFECT", "plan", "42P10"), (conflict.Kind, conflict.Phase, conflict.SqlState));
        SmokeFailure untypable = Single(report, "Synthetic.Untypable", text);
        Assert.Equal(("NEEDS-TYPES", "42P18"), (untypable.Kind, untypable.SqlState));
        Assert.Contains("params=1", untypable.Extra, StringComparison.Ordinal);
        Assert.DoesNotContain(report.Failures, static f => f.Name == "Synthetic.Good");
        Assert.Equal(2, report.Prepared);
        Assert.Equal(1, report.Planned);
    }

    [Fact]
    public async Task Runner_FlagsAnOverrideThatIsNoLongerNeeded()
    {
        List<SqlEntry> entries = [new("Synthetic.Typed", "SELECT 1 FROM member WHERE organization_id = $1", false)];
        Dictionary<string, string[]> overrides = new(StringComparer.Ordinal) { ["Synthetic.Typed"] = ["uuid"] };

        SmokeReport report = await SqlSmokeRunner.RunAsync(_connection!, entries, overrides, default).ConfigureAwait(false);

        SmokeFailure failure = Assert.Single(report.Failures);
        Assert.Equal("STALE-OVERRIDE", failure.Kind);
    }

    private static SmokeFailure Single(SmokeReport report, string name, string text)
    {
        SmokeFailure[] matches = report.Failures.Where(f => f.Name == name).ToArray();
        Assert.True(matches.Length == 1, $"expected exactly one failure for {name}:\n{text}");
        return matches[0];
    }

    private static void WriteJobSummary(string line)
    {
        string? path = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            File.AppendAllText(path, line + Environment.NewLine);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
