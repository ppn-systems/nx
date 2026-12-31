// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Npgsql;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Persistence.Migrations;

/// <summary>Golden snapshot of the migrated PostgreSQL catalog (tables, columns, policies, grants, functions, triggers).</summary>
[Trait("Category", "Integration")]
public sealed class SchemaCatalogSnapshotTests : IAsyncLifetime
{
    private const string BaselineResourceName = "Nx.Infrastructure.Migrations.Scripts.0001_baseline.sql";

    private readonly PostgresTestDatabase _postgres = new(empty: true);

    private NpgsqlDataSource? _adminDataSource;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _adminDataSource = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        if (_adminDataSource is not null)
        {
            await _adminDataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task Catalog_AfterMigrateFromEmpty_MatchesGolden()
    {
        IReadOnlyList<string> golden = SchemaCatalogDump.ReadGolden();
        IReadOnlyList<string> actual = await SchemaCatalogDump.ReadAsync(_adminDataSource!).ConfigureAwait(true);

        if (golden.Count == 0)
        {
            Assert.Fail("GOLDEN-MISSING " + SchemaCatalogDump.Describe(actual) + "\n<<<SCHEMA-CATALOG-BEGIN\n" + string.Join("\n", actual) + "\nSCHEMA-CATALOG-END>>>");
        }

        IReadOnlyList<string> diff = SchemaCatalogDump.Diff(golden, actual);
        if (diff.Count > 0)
        {
            Assert.Fail(
                "SCHEMA-DRIFT " + diff.Count + "\n" + string.Join("\n", diff.Take(200))
                + "\nIf the change is intended, replace Snapshots/schema-catalog.txt with the text between the markers (see docs/execution/87):\n<<<SCHEMA-CATALOG-BEGIN\n"
                + string.Join("\n", actual) + "\nSCHEMA-CATALOG-END>>>");
        }
    }

    [Fact]
    public async Task Dump_AfterMigrate_IsNotTruncatedToNameLength()
    {
        // A UNION column typed "name" silently truncates every line to 63 bytes; function and index definitions are far longer.
        IReadOnlyList<string> actual = await SchemaCatalogDump.ReadAsync(_adminDataSource!).ConfigureAwait(true);

        Assert.Contains(actual, static line => Encoding.UTF8.GetByteCount(line) > 200);
        Assert.Contains(actual, static line => line.StartsWith("function | CREATE OR REPLACE FUNCTION public.nx_omni_outbound_job_guard", StringComparison.Ordinal) && line.Contains("only inbound or outbound messages can be reacted to", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Baseline_AppliedAgain_LeavesCatalogUnchanged()
    {
        // The baseline is only idempotent against its own result: later scripts (for example the Organization rename) change
        // object names, so re-applying the baseline on top of a fully migrated database would recreate the old names.
        PostgresTestDatabase baselineOnly = new(empty: true, label: "baseline");
        await baselineOnly.StartAsync().ConfigureAwait(true);
        NpgsqlDataSource baselineDataSource = PostgresDataSourceFactory.Create(baselineOnly.GetConnectionString());
        try
        {
            using Stream? stream = typeof(SqlMigrationRunner).Assembly.GetManifestResourceStream(BaselineResourceName);
            Assert.NotNull(stream);
            using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string sql = await reader.ReadToEndAsync().ConfigureAwait(true);

            IReadOnlyList<string>? before = null;
            NpgsqlConnection conn = await baselineDataSource.OpenConnectionAsync().ConfigureAwait(true);
            await using (conn.ConfigureAwait(true))
            {
                for (int i = 0; i < 3; i++)
                {
                    NpgsqlTransaction tx = await conn.BeginTransactionAsync().ConfigureAwait(true);
                    await using (tx.ConfigureAwait(true))
                    {
                        using (NpgsqlCommand cmd = new(sql, conn, tx))
                        {
                            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(true);
                        }

                        await tx.CommitAsync().ConfigureAwait(true);
                    }

                    if (i == 0)
                    {
                        before = await SchemaCatalogDump.ReadAsync(baselineDataSource).ConfigureAwait(true);
                    }
                }
            }

            IReadOnlyList<string> after = await SchemaCatalogDump.ReadAsync(baselineDataSource).ConfigureAwait(true);
            IReadOnlyList<string> diff = SchemaCatalogDump.Diff(before!, after);
            Assert.True(diff.Count == 0, string.Join("\n", diff));
        }
        finally
        {
            await baselineDataSource.DisposeAsync().ConfigureAwait(true);
            await baselineOnly.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TenantTables_AfterMigrate_AllForceRowLevelSecurity()
    {
        const string query =
            """
            SELECT c.relname
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public'
              AND c.relkind = 'r'
              AND EXISTS (
                  SELECT 1 FROM pg_attribute a
                  WHERE a.attrelid = c.oid AND a.attname = 'organization_id' AND a.attnum > 0 AND NOT a.attisdropped)
              AND NOT (c.relrowsecurity AND c.relforcerowsecurity)
            ORDER BY c.relname;
            """;

        List<string> unforced = [];
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new(query, conn);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(true);
            await using (reader.ConfigureAwait(true))
            {
                while (await reader.ReadAsync().ConfigureAwait(true))
                {
                    unforced.Add(reader.GetString(0));
                }
            }
        }

        // Both are pre-auth / global lookup tables by design (token lookup before a tenant session exists, channel account registry for satellites).
        string[] actual = [.. unforced];
        Assert.Equal(["device_session_token_lookup", "omni_channel_account_registry"], actual);
    }
}
