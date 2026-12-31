// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Nalix.Codec.Security.Hashing;
using Npgsql;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Persistence.Migrations;

/// <summary>Migration 0016 renames every abbreviated schema object without touching data, grants or forced RLS.</summary>
[Trait("Category", "Integration")]
public sealed class OrganizationRenameMigrationIntegrationTests : IAsyncLifetime
{
    private const string ScriptResourcePrefix = "Nx.Infrastructure.Migrations.Scripts.";

    private static readonly Guid s_organizationId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_memberId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid s_roomId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid s_unitId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private readonly PostgresTestDatabase _postgres = new(empty: true);

    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _dataSource = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task Upgrade_FromVersion0007_RenamesObjectsAndKeepsData()
    {
        await this.ApplyScriptsThroughAsync("0007_").ConfigureAwait(true);
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES ('{s_organizationId}', 'rename-test', 'Rename test', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status)
            VALUES ('{s_organizationId}', '{s_memberId}', 'Member', 1, 1);
            INSERT INTO room (organization_id, id, kind, name, managed_source, created_by)
            VALUES ('{s_organizationId}', '{s_roomId}', 3, 'Class A', 'org_unit:class', '{s_memberId}');
            INSERT INTO org_unit (organization_id, id, kind, name, room_id, created_by)
            VALUES ('{s_organizationId}', '{s_unitId}', 1, 'Class A', '{s_roomId}', '{s_memberId}');
            INSERT INTO org_unit_member (organization_id, unit_id, member_id, assigned_by)
            VALUES ('{s_organizationId}', '{s_unitId}', '{s_memberId}', '{s_memberId}');
            """).ConfigureAwait(true);

        await SqlMigrationRunner.MigrateAsync(_dataSource!).ConfigureAwait(true);

        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM organization_unit").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM organization_unit_member").ConfigureAwait(true));
        Assert.Equal(
            1L,
            await this.ScalarAsync("SELECT count(*) FROM room WHERE managed_source = 'organization_unit:class'").ConfigureAwait(true));
        Assert.Equal(
            0L,
            await this.ScalarAsync("SELECT count(*) FROM room WHERE managed_source LIKE 'org\\_unit:%'").ConfigureAwait(true));
        Assert.Equal(
            2L,
            await this.ScalarAsync("SELECT count(*) FROM pg_class WHERE relname IN ('organization_unit', 'organization_unit_member') AND relrowsecurity AND relforcerowsecurity").ConfigureAwait(true));
        Assert.Equal(
            1L,
            await this.ScalarAsync("SELECT count(*) FROM pg_class WHERE relname = 'room' AND relrowsecurity AND relforcerowsecurity").ConfigureAwait(true));
    }

    [Fact]
    public async Task Migrate_FromEmpty_LeavesNoAbbreviatedSchemaObjectNames()
    {
        await SqlMigrationRunner.MigrateAsync(_dataSource!).ConfigureAwait(true);

        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM pg_tables WHERE tablename IN ('org_unit', 'org_unit_member')").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM pg_policies WHERE policyname ~ '(^|_)org(_|$)'").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM pg_indexes WHERE schemaname = 'public' AND indexname ~ '(^|_)org(_|$)'").ConfigureAwait(true));
        // contype 'n' is left out: PostgreSQL 18 names these NOT NULL rows itself, no script writes such a name.
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM pg_constraint c JOIN pg_namespace n ON n.oid = c.connamespace WHERE n.nspname = 'public' AND c.contype <> 'n' AND c.conname ~ '(^|_)org(_|$)'").ConfigureAwait(true));
        Assert.Equal(
            73L, // includes omni_friend_invite (migration 0068), omni_poll_action (migration 0067), omni_poll (migration 0066), staff_record_reminder (migration 0065), staff_record_file (migration 0063), omni_deal_pipeline and omni_deal_pipeline_member (migration 0061), staff_record and its six tables (migration 0062), omni_follow_up (migration 0056), omni_deal tables (migration 0055), local_data_key_share (migration 0052), poll and poll_vote (migration 0049), announcement and announcement_receipt (migration 0042), omni_answered_wait and omni_care_count (migration 0038), omni_egress_proxy (migration 0036), omni_change_counter and omni_message_change (migration 0033), omni_channel_friend_request (migration 0026), omni_conversation_marker and omni_conversation_marker_push (migration 0027), omni_message_mention (migration 0029)
            await this.ScalarAsync("SELECT count(*) FROM pg_policies WHERE policyname LIKE 'nx\\_%\\_organization\\_isolation'").ConfigureAwait(true));
        Assert.Equal(
            2L,
            await this.ScalarAsync("SELECT count(*) FROM pg_class WHERE relname IN ('organization_unit', 'organization_unit_member') AND relforcerowsecurity").ConfigureAwait(true));
    }

    [Fact]
    public async Task Migrate_Twice_RecordsRenameOnce()
    {
        await SqlMigrationRunner.MigrateAsync(_dataSource!).ConfigureAwait(true);
        await SqlMigrationRunner.MigrateAsync(_dataSource!).ConfigureAwait(true);

        Assert.Equal(
            1L,
            await this.ScalarAsync("SELECT count(*) FROM schema_migrations WHERE version = '0016_rename_org_to_organization.sql'").ConfigureAwait(true));
    }

    private async Task ApplyScriptsThroughAsync(string lastVersionPrefix)
    {
        Assembly assembly = typeof(SqlMigrationRunner).Assembly;
        string[] names =
        [
            .. assembly.GetManifestResourceNames()
                .Where(static n => n.StartsWith(ScriptResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                .OrderBy(static n => n, StringComparer.Ordinal),
        ];

        await this.ExecAsync("CREATE TABLE IF NOT EXISTS schema_migrations (version text PRIMARY KEY, checksum bytea NOT NULL, applied_at timestamptz NOT NULL DEFAULT now());").ConfigureAwait(false);
        foreach (string name in names)
        {
            string version = name[ScriptResourcePrefix.Length..];
            if (string.CompareOrdinal(version, lastVersionPrefix) > 0 && !version.StartsWith(lastVersionPrefix, StringComparison.Ordinal))
            {
                break;
            }

            using Stream stream = assembly.GetManifestResourceStream(name)!;
            using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string sql = await reader.ReadToEndAsync().ConfigureAwait(false);
            await this.ExecAsync(sql).ConfigureAwait(false);

            NpgsqlCommand record = _dataSource!.CreateCommand("INSERT INTO schema_migrations (version, checksum) VALUES ($1, $2);");
            await using (record.ConfigureAwait(false))
            {
                _ = record.Parameters.AddWithValue(version);
                _ = record.Parameters.AddWithValue(Keccak256.HashData(Encoding.UTF8.GetBytes(sql)));
                _ = await record.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand cmd = _dataSource!.CreateCommand(sql);
        _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<long> ScalarAsync(string sql)
    {
        using NpgsqlCommand cmd = _dataSource!.CreateCommand(sql);
        object? value = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        return value is long count ? count : -1L;
    }
}
