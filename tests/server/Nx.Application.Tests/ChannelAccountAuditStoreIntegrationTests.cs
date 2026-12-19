// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Channel account lifecycle audit store against real PostgreSQL as the runtime role: row shape, RLS isolation, action allow-list.</summary>
[Trait("Category", "Integration")]
public sealed class ChannelAccountAuditStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresChannelAccountAuditStore? _audit;
    private PostgresIdentityStores? _identity;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);

        NpgsqlConnection conn = await _adminDataSource.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(
                """
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                        CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                    END IF;
                END
                $$;
                """,
                conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _audit = new PostgresChannelAccountAuditStore(_runtimeDataSource);
        _identity = new PostgresIdentityStores(_runtimeDataSource);
    }

    public async Task DisposeAsync()
    {
        if (_runtimeDataSource is not null)
        {
            await _runtimeDataSource.DisposeAsync().ConfigureAwait(false);
        }

        if (_adminDataSource is not null)
        {
            await _adminDataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task Record_WritesRowWithActorTargetAndOnlyChannelAccountIdDetail()
    {
        (OrganizationId org, MemberId owner) = await this.SeedOrgAsync("audit-row").ConfigureAwait(true);
        Guid id = Guid.CreateVersion7();

        await _audit!.RecordChannelAccountEventAsync(org, owner, AuditAction.ChannelAccountRelogin, id, s_now).ConfigureAwait(true);

        AuditRow row = Assert.Single(await this.RowsAsync(org).ConfigureAwait(true));
        Assert.Equal((short)AuditAction.ChannelAccountRelogin, row.Action);
        Assert.Equal((short)AuditTargetKind.ChannelAccount, row.TargetKind);
        Assert.Equal(id, row.TargetId);
        Assert.Equal(owner.Value, row.ActorMemberId);

        // detail_json is jsonb: PostgreSQL re-serializes it with a space after the colon.
        Assert.Equal($"{{\"channelAccountId\": \"{id:D}\"}}", row.DetailJson);
    }

    [Fact]
    public async Task Record_RowIsInvisibleToAnotherOrganization()
    {
        (OrganizationId orgA, MemberId ownerA) = await this.SeedOrgAsync("audit-iso-a").ConfigureAwait(true);
        (OrganizationId orgB, _) = await this.SeedOrgAsync("audit-iso-b").ConfigureAwait(true);

        await _audit!.RecordChannelAccountEventAsync(orgA, ownerA, AuditAction.ChannelAccountDisconnected, Guid.CreateVersion7(), s_now).ConfigureAwait(true);

        _ = Assert.Single(await this.RowsAsync(orgA).ConfigureAwait(true));
        Assert.Empty(await this.RowsAsync(orgB).ConfigureAwait(true));
        Assert.Equal(0L, await this.RuntimeCountAsync(orgB).ConfigureAwait(true));
    }

    [Fact]
    public async Task Record_UnsupportedAction_Throws()
    {
        (OrganizationId org, MemberId owner) = await this.SeedOrgAsync("audit-bad").ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => _audit!.RecordChannelAccountEventAsync(org, owner, AuditAction.PasswordChanged, Guid.CreateVersion7(), s_now)).ConfigureAwait(true);

        Assert.Empty(await this.RowsAsync(org).ConfigureAwait(true));
    }

    private async Task<(OrganizationId Org, MemberId Owner)> SeedOrgAsync(string slug)
    {
        OrganizationId org = OrganizationId.NewVersion7();
        MemberId owner = MemberId.NewVersion7();
        await _identity!.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = org,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(org, s_now);
        await _identity.Roles.EnsureSystemRolesSeededAsync(org, roles).ConfigureAwait(false);
        Guid ownerRole = roles.Single(r => r.Slug == SystemRoleCatalog.OwnerSlug).Id.Value;
        await _identity.Credentials.CreateProvisionedMemberAsync(
            org,
            new MemberRecord
            {
                OrganizationId = org,
                Id = owner,
                DisplayName = "Owner",
                EmailNormalized = $"{slug}-owner@x.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_now,
            },
            [new MemberRoleAssignment(new RoleId(ownerRole), null)],
            AuditLogEntry.Create(org, null, AuditAction.MemberProvisioned, s_now, targetMemberId: owner)).ConfigureAwait(false);
        return (org, owner);
    }

    private async Task<IReadOnlyList<AuditRow>> RowsAsync(OrganizationId org)
    {
        List<AuditRow> rows = [];
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(
                "SELECT action, target_kind, target_id, actor_member_id, detail_json::text FROM audit_log WHERE organization_id = $1 AND action IN (19, 20, 21, 22) ORDER BY id;",
                conn);
            _ = cmd.Parameters.AddWithValue(org.Value);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    rows.Add(new AuditRow(reader.GetInt16(0), reader.GetInt16(1), reader.GetGuid(2), reader.GetGuid(3), reader.GetString(4)));
                }
            }
        }

        return rows;
    }

    /// <summary>Counts audit rows visible to the runtime role with the tenant set to <paramref name="org"/> (forced RLS).</summary>
    private async Task<long> RuntimeCountAsync(OrganizationId org)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_runtimeDataSource!, org).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new("SELECT count(*) FROM audit_log WHERE action IN (19, 20, 21, 22)", session.Connection, session.Transaction);
            return (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private sealed record AuditRow(short Action, short TargetKind, Guid TargetId, Guid ActorMemberId, string DetailJson);
}
