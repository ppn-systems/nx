// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Npgsql;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>
/// Temporary proof (prompt 87, commit 1 only): the single baseline script produces a catalog identical to the thirteen
/// legacy scripts. Deleted together with the legacy scripts in commit 2.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BaselineEquivalenceIntegrationTests : IAsyncLifetime
{
    private const string ScriptPrefix = "Nx.Infrastructure.Migrations.Scripts.";
    private const string BaselineSuffix = ".0001_baseline.sql";

    // Exact diff lines ("- legacy line" / "+ baseline line") that are known PostgreSQL artefacts. Intentionally empty:
    // every entry needs a "//" reason and a sentence in the pull request body.
    private static readonly string[] s_justifiedDifferences = [];

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _legacy;
    private NpgsqlDataSource? _baseline;
    private NpgsqlDataSource? _legacyPlus;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
        foreach (string statement in new[] { "CREATE DATABASE nx_legacy", "CREATE DATABASE nx_baseline", "CREATE DATABASE nx_legacy_plus" })
        {
            using NpgsqlCommand create = _adminDataSource.CreateCommand(statement);
            _ = await create.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        _legacy = CreateDataSource(adminConnStr, "nx_legacy");
        _baseline = CreateDataSource(adminConnStr, "nx_baseline");
        _legacyPlus = CreateDataSource(adminConnStr, "nx_legacy_plus");
    }

    public async Task DisposeAsync()
    {
        foreach (NpgsqlDataSource? dataSource in new[] { _legacy, _baseline, _legacyPlus, _adminDataSource })
        {
            if (dataSource is not null)
            {
                await dataSource.DisposeAsync().ConfigureAwait(false);
            }
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task Catalog_BaselineOnEmpty_EqualsLegacyScripts()
    {
        IReadOnlyList<string> legacyScripts = LegacyResources();
        IReadOnlyList<string> baselineScripts = BaselineResources();
        Assert.Equal(13, legacyScripts.Count);
        _ = Assert.Single(baselineScripts);

        await ApplyAsync(_legacy!, legacyScripts).ConfigureAwait(true);
        await ApplyAsync(_baseline!, baselineScripts).ConfigureAwait(true);

        IReadOnlyList<string> legacyDump = await SchemaCatalogDump.ReadAsync(_legacy!).ConfigureAwait(true);
        IReadOnlyList<string> baselineDump = await SchemaCatalogDump.ReadAsync(_baseline!).ConfigureAwait(true);

        // Guard against a vacuous equality (an empty or truncated dump on both sides).
        Assert.True(legacyDump.Count > 1000, "legacy dump too small: " + SchemaCatalogDump.Describe(legacyDump));
        Assert.True(legacyDump.Count(static l => l.StartsWith("table | ", StringComparison.Ordinal)) >= 38);
        Assert.True(legacyDump.Count(static l => l.StartsWith("policy | ", StringComparison.Ordinal)) >= 35);
        Assert.Contains("table | omni_message kind=r rls=true force=true opts= owner=<owner>", legacyDump);

        string[] lines =
        [
            .. SchemaCatalogDump.Diff(legacyDump, baselineDump)
                .Where(static l => !s_justifiedDifferences.Contains(l, StringComparer.Ordinal)),
        ];

        string summary = $"baseline-equivalence: legacy {SchemaCatalogDump.Describe(legacyDump)} baseline {SchemaCatalogDump.Describe(baselineDump)} diff={lines.Length}";
        string? summaryFile = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        if (!string.IsNullOrEmpty(summaryFile))
        {
            await File.AppendAllTextAsync(summaryFile, summary + "\n").ConfigureAwait(true);
        }

        Assert.True(lines.Length == 0, summary + "\n" + string.Join("\n", lines));
    }

    [Fact]
    public async Task Catalog_BaselineOnLegacyMigrated_IsUnchanged()
    {
        await ApplyAsync(_legacyPlus!, LegacyResources()).ConfigureAwait(true);
        IReadOnlyList<string> before = await SchemaCatalogDump.ReadAsync(_legacyPlus!).ConfigureAwait(true);
        Assert.True(before.Count > 1000);

        await ApplyAsync(_legacyPlus!, BaselineResources()).ConfigureAwait(true);
        IReadOnlyList<string> after = await SchemaCatalogDump.ReadAsync(_legacyPlus!).ConfigureAwait(true);

        IReadOnlyList<string> diff = SchemaCatalogDump.Diff(before, after);
        Assert.True(diff.Count == 0, string.Join("\n", diff));
    }

    [Fact]
    public async Task Catalog_BaselineAppliedTwice_IsUnchanged()
    {
        await ApplyAsync(_baseline!, BaselineResources()).ConfigureAwait(true);
        IReadOnlyList<string> first = await SchemaCatalogDump.ReadAsync(_baseline!).ConfigureAwait(true);
        Assert.True(first.Count > 1000);

        await ApplyAsync(_baseline!, BaselineResources()).ConfigureAwait(true);
        IReadOnlyList<string> second = await SchemaCatalogDump.ReadAsync(_baseline!).ConfigureAwait(true);

        IReadOnlyList<string> diff = SchemaCatalogDump.Diff(first, second);
        Assert.True(diff.Count == 0, string.Join("\n", diff));
    }

    private static NpgsqlDataSource CreateDataSource(string adminConnectionString, string database)
    {
        NpgsqlConnectionStringBuilder builder = new(adminConnectionString) { Database = database };
        return PostgresDataSourceFactory.Create(builder.ConnectionString);
    }

    private static IReadOnlyList<string> AllScriptResources() =>
    [
        .. typeof(SqlMigrationRunner).Assembly.GetManifestResourceNames()
            .Where(static n => n.StartsWith(ScriptPrefix, StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            .OrderBy(static n => n, StringComparer.Ordinal),
    ];

    private static IReadOnlyList<string> LegacyResources() =>
        [.. AllScriptResources().Where(static n => !n.EndsWith(BaselineSuffix, StringComparison.Ordinal))];

    private static IReadOnlyList<string> BaselineResources() =>
        [.. AllScriptResources().Where(static n => n.EndsWith(BaselineSuffix, StringComparison.Ordinal))];

    // Same execution as SqlMigrationRunner (one command per script, one transaction per script) without touching schema_migrations.
    private static async Task ApplyAsync(NpgsqlDataSource dataSource, IEnumerable<string> resourceNames)
    {
        Assembly assembly = typeof(SqlMigrationRunner).Assembly;
        NpgsqlConnection conn = await dataSource.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            foreach (string resourceName in resourceNames)
            {
                using Stream? stream = assembly.GetManifestResourceStream(resourceName);
                Assert.NotNull(stream);
                using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                string sql = await reader.ReadToEndAsync().ConfigureAwait(false);

                NpgsqlTransaction tx = await conn.BeginTransactionAsync().ConfigureAwait(false);
                await using (tx.ConfigureAwait(false))
                {
                    using (NpgsqlCommand cmd = new(sql, conn, tx))
                    {
                        _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
                    }

                    await tx.CommitAsync().ConfigureAwait(false);
                }
            }
        }
    }
}
