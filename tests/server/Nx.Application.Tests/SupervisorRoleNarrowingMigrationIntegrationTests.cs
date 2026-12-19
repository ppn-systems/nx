// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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

namespace Nx.Application.Tests;

/// <summary>Migration 0018 narrows only system Supervisor rows that still equal the previously seeded array.</summary>
[Trait("Category", "Integration")]
public sealed class SupervisorRoleNarrowingMigrationIntegrationTests : IAsyncLifetime
{
    private const string ScriptResourcePrefix = "Nx.Infrastructure.Migrations.Scripts.";
    private const string MigrationName = "0018_narrow_supervisor_system_role.sql";

    private const string OldSupervisor = "'session.manage_own','profile.password.change_own','organization.member.read','organization.role.read','chat.*','omnichannel.*'";
    private const string NewSupervisor = "session.manage_own,profile.password.change_own,organization.member.read,organization.role.read,chat.direct.open,chat.channel.join_public,chat.channel.create_public,chat.channel.create_private,chat.message.post,chat.message.edit_own,chat.message.delete_own,chat.message.pin,chat.mention.all,chat.room.manage_members,omnichannel.*";

    private static readonly Guid s_organizationA = Guid.Parse("a1111111-1111-1111-1111-111111111111");
    private static readonly Guid s_organizationB = Guid.Parse("b2222222-2222-2222-2222-222222222222");
    private static readonly Guid s_organizationC = Guid.Parse("c3333333-3333-3333-3333-333333333333");
    private static readonly Guid s_supervisorA = Guid.Parse("a1000000-0000-4000-8000-000000000001");
    private static readonly Guid s_supervisorB = Guid.Parse("b2000000-0000-4000-8000-000000000001");
    private static readonly Guid s_supervisorC = Guid.Parse("c3000000-0000-4000-8000-000000000001");
    private static readonly Guid s_adminA = Guid.Parse("a1000000-0000-4000-8000-000000000002");
    private static readonly Guid s_memberRoleA = Guid.Parse("a1000000-0000-4000-8000-000000000003");
    private static readonly Guid s_customA = Guid.Parse("a1000000-0000-4000-8000-000000000004");
    private static readonly Guid s_memberA = Guid.Parse("a1000000-0000-4000-8000-0000000000aa");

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
    public async Task Script0018_NarrowsOnlyExactOldSeededSupervisorRows()
    {
        await this.ApplyScriptsThroughAsync("0016_").ConfigureAwait(true);
        await this.SeedAsync().ConfigureAwait(true);

        string untouchedBefore = await this.TextAsync(UntouchedSnapshotSql).ConfigureAwait(true);
        string memberRoleBefore = await this.TextAsync("SELECT coalesce(string_agg(organization_id || '/' || member_id || '/' || role_id || '/' || assigned_at, ';' ORDER BY member_id), '') FROM member_role").ConfigureAwait(true);
        string customBefore = await this.TextAsync($"SELECT array_to_string(permissions, ',') FROM organization_role WHERE id = '{s_customA}'").ConfigureAwait(true);
        string divergentBefore = await this.TextAsync($"SELECT array_to_string(permissions, ',') FROM organization_role WHERE id = '{s_supervisorC}'").ConfigureAwait(true);

        long changed = await this.RunMigrationScriptAsync().ConfigureAwait(true);

        // (a) both old-seed Supervisor rows carry the new 15-element array
        Assert.Equal(2L, changed);
        foreach (Guid id in new[] { s_supervisorA, s_supervisorB })
        {
            Assert.Equal(NewSupervisor, await this.TextAsync($"SELECT array_to_string(permissions, ',') FROM organization_role WHERE id = '{id}'").ConfigureAwait(true));
        }

        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM organization_role WHERE slug = 'supervisor' AND is_system AND ('chat.*' = ANY(permissions) OR 'chat.message.delete_any' = ANY(permissions)) AND organization_id <> '" + s_organizationC + "'").ConfigureAwait(true));

        // (b) custom role with a supervisor-like slug is unchanged
        Assert.Equal(customBefore, await this.TextAsync($"SELECT array_to_string(permissions, ',') FROM organization_role WHERE id = '{s_customA}'").ConfigureAwait(true));

        // (c) divergent (hand-edited) system row is unchanged
        Assert.Equal(divergentBefore, await this.TextAsync($"SELECT array_to_string(permissions, ',') FROM organization_role WHERE id = '{s_supervisorC}'").ConfigureAwait(true));

        // (d) other system roles are byte-identical
        Assert.Equal(untouchedBefore, await this.TextAsync(UntouchedSnapshotSql).ConfigureAwait(true));

        // (e) member_role rows are untouched
        Assert.Equal(memberRoleBefore, await this.TextAsync("SELECT coalesce(string_agg(organization_id || '/' || member_id || '/' || role_id || '/' || assigned_at, ';' ORDER BY member_id), '') FROM member_role").ConfigureAwait(true));

        // (f) second run changes zero rows
        Assert.Equal(0L, await this.RunMigrationScriptAsync().ConfigureAwait(true));

        // (g) forced row level security is restored
        Assert.Equal(
            1L,
            await this.ScalarAsync("SELECT count(*) FROM pg_class WHERE relname = 'organization_role' AND relrowsecurity AND relforcerowsecurity").ConfigureAwait(true));
    }

    private static string UntouchedSnapshotSql
        => "SELECT coalesce(string_agg(id || '/' || slug || '/' || priority || '/' || authority_tier || '/' || is_system || '/' || array_to_string(permissions, ',') || '/' || array_to_string(inherits, ','), ';' ORDER BY id), '') "
         + $"FROM organization_role WHERE slug IN ('admin', 'member') OR id IN ('{s_customA}', '{s_supervisorC}')";

    private async Task SeedAsync()
    {
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES
                ('{s_organizationA}', 'supervisor-a', 'Supervisor A', 1),
                ('{s_organizationB}', 'supervisor-b', 'Supervisor B', 1),
                ('{s_organizationC}', 'supervisor-c', 'Supervisor C', 1);
            """).ConfigureAwait(true);

        // Rows are inserted with FORCE lifted because the test connection does not set the nx.organization_id GUC.
        await this.ExecAsync(
            $"""
            ALTER TABLE organization_role NO FORCE ROW LEVEL SECURITY;
            ALTER TABLE member_role NO FORCE ROW LEVEL SECURITY;
            ALTER TABLE member NO FORCE ROW LEVEL SECURITY;
            INSERT INTO organization_role (organization_id, id, slug, display_name, priority, authority_tier, is_system, permissions) VALUES
                ('{s_organizationA}', '{s_supervisorA}', 'supervisor', 'Supervisor', 160, 3, true, ARRAY[{OldSupervisor}]),
                ('{s_organizationA}', '{s_adminA}', 'admin', 'Administrator', 200, 4, true, ARRAY['organization.*','chat.*','omnichannel.*']),
                ('{s_organizationA}', '{s_memberRoleA}', 'member', 'Member', 100, 1, true, ARRAY['chat.message.post','chat.mention.all']),
                ('{s_organizationA}', '{s_customA}', 'supervisor-lead', 'Supervisor Lead', 150, 3, false, ARRAY['chat.*']),
                ('{s_organizationB}', '{s_supervisorB}', 'supervisor', 'Supervisor', 160, 3, true, ARRAY[{OldSupervisor}]),
                ('{s_organizationC}', '{s_supervisorC}', 'supervisor', 'Supervisor', 160, 3, true, ARRAY['chat.*','omnichannel.*']);
            INSERT INTO member (organization_id, id, display_name, organization_role, status)
            VALUES ('{s_organizationA}', '{s_memberA}', 'Supervisor member', 1, 1);
            INSERT INTO member_role (organization_id, member_id, role_id)
            VALUES ('{s_organizationA}', '{s_memberA}', '{s_supervisorA}');
            ALTER TABLE organization_role FORCE ROW LEVEL SECURITY;
            ALTER TABLE member_role FORCE ROW LEVEL SECURITY;
            ALTER TABLE member FORCE ROW LEVEL SECURITY;
            """).ConfigureAwait(true);
    }

    private async Task<long> RunMigrationScriptAsync()
    {
        Assembly assembly = typeof(SqlMigrationRunner).Assembly;
        using Stream stream = assembly.GetManifestResourceStream(ScriptResourcePrefix + MigrationName)
            ?? throw new InvalidOperationException($"Embedded migration '{MigrationName}' was not found.");
        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string sql = await reader.ReadToEndAsync().ConfigureAwait(false);

        // Count the rows whose permissions differ before/after the script (the script's own UPDATE is multi-statement, so diff a snapshot).
        string before = await this.TextAsync("SELECT coalesce(string_agg(id || '=' || array_to_string(permissions, ','), ';' ORDER BY id), '') FROM (SELECT id, permissions FROM organization_role) r").ConfigureAwait(false);
        await this.ExecAsync(sql).ConfigureAwait(false);
        string after = await this.TextAsync("SELECT coalesce(string_agg(id || '=' || array_to_string(permissions, ','), ';' ORDER BY id), '') FROM (SELECT id, permissions FROM organization_role) r").ConfigureAwait(false);

        string[] beforeRows = before.Split(';', StringSplitOptions.RemoveEmptyEntries);
        string[] afterRows = after.Split(';', StringSplitOptions.RemoveEmptyEntries);
        return beforeRows.Zip(afterRows).LongCount(static pair => !string.Equals(pair.First, pair.Second, StringComparison.Ordinal));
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

    private async Task<string> TextAsync(string sql)
    {
        using NpgsqlCommand cmd = _dataSource!.CreateCommand(sql);
        object? value = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        return value as string ?? string.Empty;
    }
}
