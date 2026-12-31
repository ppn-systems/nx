// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Accounts;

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
        (OrganizationId organization, MemberId owner) = await this.SeedOrganizationAsync("audit-row").ConfigureAwait(true);
        Guid id = Guid.CreateVersion7();

        await _audit!.RecordChannelAccountEventAsync(organization, owner, AuditAction.ChannelAccountRelogin, id, s_now).ConfigureAwait(true);

        AuditRow row = Assert.Single(await this.RowsAsync(organization).ConfigureAwait(true));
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
        (OrganizationId organizationA, MemberId ownerA) = await this.SeedOrganizationAsync("audit-iso-a").ConfigureAwait(true);
        (OrganizationId organizationB, _) = await this.SeedOrganizationAsync("audit-iso-b").ConfigureAwait(true);

        await _audit!.RecordChannelAccountEventAsync(organizationA, ownerA, AuditAction.ChannelAccountDisconnected, Guid.CreateVersion7(), s_now).ConfigureAwait(true);

        _ = Assert.Single(await this.RowsAsync(organizationA).ConfigureAwait(true));
        Assert.Empty(await this.RowsAsync(organizationB).ConfigureAwait(true));
        Assert.Equal(0L, await this.RuntimeCountAsync(organizationB).ConfigureAwait(true));
    }

    [Fact]
    public async Task Record_UnsupportedAction_Throws()
    {
        (OrganizationId organization, MemberId owner) = await this.SeedOrganizationAsync("audit-bad").ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => _audit!.RecordChannelAccountEventAsync(organization, owner, AuditAction.PasswordChanged, Guid.CreateVersion7(), s_now)).ConfigureAwait(true);

        Assert.Empty(await this.RowsAsync(organization).ConfigureAwait(true));
    }

    private async Task<(OrganizationId Organization, MemberId Owner)> SeedOrganizationAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId owner = MemberId.NewVersion7();
        await _identity!.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, s_now);
        await _identity.Roles.EnsureSystemRolesSeededAsync(organization, roles).ConfigureAwait(false);
        Guid ownerRole = roles.Single(r => r.Slug == SystemRoleCatalog.OwnerSlug).Id.Value;
        await _identity.Credentials.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = owner,
                DisplayName = "Owner",
                EmailNormalized = $"{slug}-owner@x.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_now,
            },
            [new MemberRoleAssignment(new RoleId(ownerRole), null)],
            AuditLogEntry.Create(organization, null, AuditAction.MemberProvisioned, s_now, targetMemberId: owner)).ConfigureAwait(false);
        return (organization, owner);
    }

    private async Task<IReadOnlyList<AuditRow>> RowsAsync(OrganizationId organization)
    {
        List<AuditRow> rows = [];
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(
                "SELECT action, target_kind, target_id, actor_member_id, detail_json::text FROM audit_log WHERE organization_id = $1 AND action IN (19, 20, 21, 22) ORDER BY id;",
                conn);
            _ = cmd.Parameters.AddWithValue(organization.Value);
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

    /// <summary>Counts audit rows visible to the runtime role with the tenant set to <paramref name="organization"/> (forced RLS).</summary>
    private async Task<long> RuntimeCountAsync(OrganizationId organization)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_runtimeDataSource!, organization).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new("SELECT count(*) FROM audit_log WHERE action IN (19, 20, 21, 22)", session.Connection, session.Transaction);
            return (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private sealed record AuditRow(short Action, short TargetKind, Guid TargetId, Guid ActorMemberId, string DetailJson);
}
