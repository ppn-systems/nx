// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Server.TestDoubles.Identity;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Identity;

[Trait("Category", "Integration")]
public sealed class AuditLogStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;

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
    public async Task ListAuditLog_FilterByActor_ReturnsOnlyThatActor()
    {
        Seeded seeded = await this.SeedAsync("al-actor").ConfigureAwait(true);

        IReadOnlyList<AuditLogListItem> rows = await seeded.Store.Audit
            .ListAuditEntriesAsync(seeded.Organization, new AuditLogQuery { ActorMemberId = seeded.ActorB, Limit = 50 })
            .ConfigureAwait(true);

        AuditLogListItem row = Assert.Single(rows);
        Assert.Equal(seeded.ActorB, row.Entry.ActorMemberId);
        Assert.Equal("Actor B", row.ActorDisplayName);
    }

    [Fact]
    public async Task ListAuditLog_FilterByAction_ReturnsOnlyThatAction()
    {
        Seeded seeded = await this.SeedAsync("al-action").ConfigureAwait(true);

        IReadOnlyList<AuditLogListItem> rows = await seeded.Store.Audit
            .ListAuditEntriesAsync(seeded.Organization, new AuditLogQuery { Actions = [AuditAction.CustomRoleUpserted], Limit = 50 })
            .ConfigureAwait(true);

        AuditLogListItem row = Assert.Single(rows);
        Assert.Equal(AuditAction.CustomRoleUpserted, row.Entry.Action);
    }

    [Fact]
    public async Task ListAuditLog_BeforeId_ReturnsOlderRowsOnly()
    {
        Seeded seeded = await this.SeedAsync("al-before").ConfigureAwait(true);

        IReadOnlyList<AuditLogListItem> all = await seeded.Store.Audit
            .ListAuditEntriesAsync(seeded.Organization, new AuditLogQuery { Limit = 50 })
            .ConfigureAwait(true);
        Assert.True(all.Count >= 3);
        Assert.Equal(seeded.NewestId, all[0].Entry.Id);

        IReadOnlyList<AuditLogListItem> older = await seeded.Store.Audit
            .ListAuditEntriesAsync(seeded.Organization, new AuditLogQuery { BeforeId = all[1].Entry.Id, Limit = 50 })
            .ConfigureAwait(true);

        Assert.Equal(all.Count - 2, older.Count);
        Assert.DoesNotContain(older, item => item.Entry.Id == all[0].Entry.Id || item.Entry.Id == all[1].Entry.Id);
    }

    [Fact]
    public async Task ListAuditLog_OtherOrganization_ReturnsNoRows()
    {
        Seeded seeded = await this.SeedAsync("al-iso-a").ConfigureAwait(true);
        OrganizationId other = OrganizationId.NewVersion7();
        await seeded.Store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = other,
            Slug = "al-iso-b",
            Name = "Other",
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(true);

        IReadOnlyList<AuditLogListItem> rows = await seeded.Store.Audit
            .ListAuditEntriesAsync(other, new AuditLogQuery { Limit = 50 })
            .ConfigureAwait(true);

        Assert.Empty(rows);
    }

    [Fact]
    public async Task AuditLog_UpdateOrDeleteAsAppRole_FailsWith42501()
    {
        _ = await this.SeedAsync("al-immutable").ConfigureAwait(true);

        NpgsqlConnection conn = await _runtimeDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand update = new("UPDATE audit_log SET action = 1;", conn);
            PostgresException updateEx = await Assert.ThrowsAsync<PostgresException>(update.ExecuteNonQueryAsync).ConfigureAwait(true);
            Assert.Equal("42501", updateEx.SqlState);

            using NpgsqlCommand delete = new("DELETE FROM audit_log;", conn);
            PostgresException deleteEx = await Assert.ThrowsAsync<PostgresException>(delete.ExecuteNonQueryAsync).ConfigureAwait(true);
            Assert.Equal("42501", deleteEx.SqlState);
        }
    }

    private async Task<Seeded> SeedAsync(string slug)
    {
        PostgresIdentityStores store = new(_runtimeDataSource!);
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId actorA = MemberId.NewVersion7();
        MemberId actorB = MemberId.NewVersion7();

        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(true);

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, s_now);
        await store.Roles.EnsureSystemRolesSeededAsync(organization, roles).ConfigureAwait(true);
        RoleId memberRole = roles[2].Id;

        Guid newest = Guid.Empty;
        (MemberId Id, string Name, AuditAction Action, MemberId? Actor)[] plan =
        [
            (actorA, "Actor A", AuditAction.MemberProvisioned, null),
            (actorB, "Actor B", AuditAction.MemberProvisioned, actorB),
            (MemberId.NewVersion7(), "Member C", AuditAction.CustomRoleUpserted, actorA),
        ];

        // Ids are explicit UUIDv7 values with distinct timestamps so ordering is deterministic.
        for (int i = 0; i < plan.Length; i++)
        {
            Guid auditId = Guid.CreateVersion7(s_now.AddSeconds(i));
            newest = auditId;
            AuditAction action = plan[i].Action;
            await store.Credentials.CreateProvisionedMemberAsync(
                organization,
                new MemberRecord
                {
                    OrganizationId = organization,
                    Id = plan[i].Id,
                    DisplayName = plan[i].Name,
                    EmailNormalized = $"{slug}-{i}@x.vn",
                    Role = OrganizationRole.Member,
                    Status = MemberStatus.Active,
                    PasswordHash = "hash",
                    CreatedAt = s_now,
                },
                [new MemberRoleAssignment(memberRole, null)],
                new AuditLogEntry
                {
                    OrganizationId = organization,
                    Id = auditId,
                    ActorMemberId = plan[i].Actor,
                    TargetMemberId = plan[i].Id,
                    TargetKind = AuditTargetKind.Member,
                    TargetId = plan[i].Id.Value,
                    Action = action,
                    CreatedAt = s_now.AddSeconds(i),
                }).ConfigureAwait(true);
        }

        return new Seeded(store, organization, actorA, actorB, newest);
    }

    private sealed record Seeded(PostgresIdentityStores Store, OrganizationId Organization, MemberId ActorA, MemberId ActorB, Guid NewestId);
}
