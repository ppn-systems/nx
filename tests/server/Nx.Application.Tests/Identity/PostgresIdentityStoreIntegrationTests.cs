// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Security;
using Npgsql;
using Nx.Server.TestDoubles.Identity;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Identity;

[Trait("Category", "Integration")]
public sealed class PostgresIdentityStoreIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);

        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);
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
    public async Task Migrations_VietnameseUnaccentAndFtsConfig_WorkAsExpected()
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand unaccentCmd = new("SELECT nx_unaccent('Nguyễn Văn Đạt');", conn);
            object? scalar = await unaccentCmd.ExecuteScalarAsync().ConfigureAwait(true);
            Assert.Equal("Nguyen Van Dat", scalar as string);

            using NpgsqlCommand ftsCmd = new(
                "SELECT to_tsvector('nx_vi', 'Trường Đại học') @@ plainto_tsquery('nx_vi', 'truong dai hoc');",
                conn);
            object? matched = await ftsCmd.ExecuteScalarAsync().ConfigureAwait(true);
            Assert.Equal(true, matched);
        }
    }

    [Fact]
    public async Task RuntimeRole_WithoutOrganizationContext_FailsClosedOnTenantTablesAndBlocksAuditDelete()
    {
        NpgsqlConnection conn = await _runtimeDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand memberCmd = new("SELECT count(*) FROM member;", conn);
            _ = await Assert.ThrowsAsync<PostgresException>(memberCmd.ExecuteScalarAsync).ConfigureAwait(true);

            using NpgsqlCommand auditDeleteCmd = new("DELETE FROM audit_log;", conn);
            PostgresException deleteEx = await Assert.ThrowsAsync<PostgresException>(auditDeleteCmd.ExecuteNonQueryAsync).ConfigureAwait(true);
            Assert.Equal("42501", deleteEx.SqlState);
        }
    }

    [Fact]
    public async Task Store_EnforcesTwoOrganizationIsolationAndTokenRotation()
    {
        PostgresIdentityStores store = new(_runtimeDataSource!);
        DateTimeOffset now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

        OrganizationId organizationA = OrganizationId.NewVersion7();
        OrganizationId organizationB = OrganizationId.NewVersion7();
        MemberId memberA = MemberId.NewVersion7();
        MemberId memberB = MemberId.NewVersion7();

        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organizationA,
            Slug = "pg-a",
            Name = "PG Organization A",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(true);

        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organizationB,
            Slug = "pg-b",
            Name = "PG Organization B",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(true);

        IReadOnlyList<OrganizationRoleDefinition> rolesAInit = SystemRoleCatalog.CreateSystemRoles(organizationA, now);
        IReadOnlyList<OrganizationRoleDefinition> rolesBInit = SystemRoleCatalog.CreateSystemRoles(organizationB, now);
        await store.Roles.EnsureSystemRolesSeededAsync(organizationA, rolesAInit).ConfigureAwait(true);
        await store.Roles.EnsureSystemRolesSeededAsync(organizationB, rolesBInit).ConfigureAwait(true);
        RoleId adminRoleA = rolesAInit[1].Id;
        RoleId memberRoleB = rolesBInit[2].Id;

        await store.Credentials.CreateProvisionedMemberAsync(
            organizationA,
            new MemberRecord
            {
                OrganizationId = organizationA,
                Id = memberA,
                DisplayName = "Nguyễn Văn A",
                EmailNormalized = "a@a.vn",
                Role = OrganizationRole.Admin,
                Status = MemberStatus.Active,
                PasswordHash = "hash-a",
                CreatedAt = now,
            },
            [new MemberRoleAssignment(adminRoleA, null)],
            new AuditLogEntry
            {
                OrganizationId = organizationA,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberA,
                TargetMemberId = memberA,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).ConfigureAwait(true);

        await store.Credentials.CreateProvisionedMemberAsync(
            organizationB,
            new MemberRecord
            {
                OrganizationId = organizationB,
                Id = memberB,
                DisplayName = "Trần Thị B",
                EmailNormalized = "b@b.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash-b",
                CreatedAt = now,
            },
            [new MemberRoleAssignment(memberRoleB, null)],
            new AuditLogEntry
            {
                OrganizationId = organizationB,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberB,
                TargetMemberId = memberB,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).ConfigureAwait(true);

        // Organization A cannot read Organization B's member even when passing Organization B's IDs!
        Assert.Null(await store.Members.GetMemberAsync(organizationA, memberB).ConfigureAwait(true));
        Assert.Null(await store.Members.FindMemberByEmailAsync(organizationA, "b@b.vn").ConfigureAwait(true));

        (_, byte[] hashB1) = SessionToken.Mint();
        DeviceSessionId sessionBId = DeviceSessionId.NewVersion7();
        _ = await store.Sessions.CompletePasswordSignInAsync(
            organizationB,
            (await store.Members.GetMemberAsync(organizationB, memberB).ConfigureAwait(true))!,
            new DeviceSessionRecord
            {
                OrganizationId = organizationB,
                Id = sessionBId,
                MemberId = memberB,
                DeviceId = Guid.NewGuid(),
                DeviceName = "Phone",
                TokenHash = hashB1,
                CreatedAt = now,
                LastSeenAt = now,
                IdleExpiresAt = now.AddDays(30),
                AbsoluteExpiresAt = now.AddDays(90),
            },
            new AuditLogEntry
            {
                OrganizationId = organizationB,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberB,
                TargetMemberId = memberB,
                TargetSessionId = sessionBId,
                Action = AuditAction.PasswordSignInSucceeded,
                CreatedAt = now,
            }, [], static _ => throw new InvalidOperationException("No device limit is set.")).ConfigureAwait(true);

        // Organization A cannot read, revoke, or see audit logs for Organization B's session.
        Assert.Null(await store.Sessions.GetDeviceSessionAsync(organizationA, sessionBId).ConfigureAwait(true));
        IReadOnlyList<AuditLogListItem> organizationAAudits = await store.Audit.ListAuditEntriesAsync(organizationA, new AuditLogQuery { Limit = 50 }).ConfigureAwait(true);
        Assert.DoesNotContain(organizationAAudits, a => a.Entry.TargetMemberId == memberB);
        bool crossRevoke = await store.Sessions.RevokeDeviceSessionAsync(
            organizationA,
            sessionBId,
            null,
            SessionRevokeReason.AdminRevoked,
            now,
            new AuditLogEntry
            {
                OrganizationId = organizationA,
                Id = Guid.CreateVersion7(),
                Action = AuditAction.SessionRevoked,
                CreatedAt = now,
            }).ConfigureAwait(true);
        Assert.False(crossRevoke);

        // Organization B rotation keeps lookup table working for active and previous tokens.
        (_, byte[] hashB2) = SessionToken.Mint();
        DeviceSessionRecord? rotated = await store.Sessions.RotateDeviceSessionTokenAsync(
            organizationB,
            sessionBId,
            hashB1,
            hashB2,
            now.AddSeconds(60),
            now.AddSeconds(1),
            now.AddDays(30)).ConfigureAwait(true);
        Assert.NotNull(rotated);
        _ = Assert.NotNull(await store.Sessions.ResolveSessionByTokenHashAsync(hashB1).ConfigureAwait(true));
        _ = Assert.NotNull(await store.Sessions.ResolveSessionByTokenHashAsync(hashB2).ConfigureAwait(true));

        IReadOnlyList<AuditLogListItem> organizationBAudits = await store.Audit.ListAuditEntriesAsync(organizationB, new AuditLogQuery { Limit = 50 }).ConfigureAwait(true);
        Assert.Equal(2, organizationBAudits.Count);
    }

    [Fact]
    public async Task StandaloneAuthAndRbac_RolesAndMembersAreTenantIsolated()
    {
        PostgresIdentityStores store = new(_runtimeDataSource!);
        DateTimeOffset now = new(2026, 12, 17, 13, 0, 0, TimeSpan.Zero);

        OrganizationId organizationA = OrganizationId.NewVersion7();
        OrganizationId organizationB = OrganizationId.NewVersion7();

        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organizationA,
            Slug = "rbac-organization-a",
            Name = "RBAC Organization A",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(true);

        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organizationB,
            Slug = "rbac-organization-b",
            Name = "RBAC Organization B",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(true);

        OrganizationRecord? bySlug = await store.Organizations.GetOrganizationBySlugAsync("RBAC-ORGANIZATION-A").ConfigureAwait(true);
        Assert.NotNull(bySlug);
        Assert.Equal(organizationA, bySlug.Id);

        IReadOnlyList<OrganizationRoleDefinition> systemRolesA = SystemRoleCatalog.CreateSystemRoles(organizationA, now);
        await store.Roles.EnsureSystemRolesSeededAsync(organizationA, systemRolesA).ConfigureAwait(true);

        IReadOnlyList<OrganizationRoleDefinition> rolesA = await store.Roles.ListOrganizationRolesAsync(organizationA).ConfigureAwait(true);
        IReadOnlyList<OrganizationRoleDefinition> rolesB = await store.Roles.ListOrganizationRolesAsync(organizationB).ConfigureAwait(true);
        Assert.Equal(8, rolesA.Count);
        Assert.Empty(rolesB);

        RoleId memberRoleA = rolesA[0].Id;
        MemberId aliceId = MemberId.NewVersion7();
        await store.Credentials.CreateProvisionedMemberAsync(
            organizationA,
            new MemberRecord
            {
                OrganizationId = organizationA,
                Id = aliceId,
                DisplayName = "Alice",
                EmailNormalized = "alice@a.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Invited,
                PasswordHash = "pbkdf2-sha512$1000$abc$def",
                MustChangePassword = true,
                CreatedAt = now,
            },
            [new MemberRoleAssignment(memberRoleA, null)],
            new AuditLogEntry
            {
                OrganizationId = organizationA,
                Id = Guid.CreateVersion7(),
                TargetMemberId = aliceId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).ConfigureAwait(true);

        Assert.NotNull(await store.Members.FindMemberByEmailAsync(organizationA, "alice@a.vn").ConfigureAwait(true));
        Assert.Null(await store.Members.FindMemberByEmailAsync(organizationB, "alice@a.vn").ConfigureAwait(true));
        Assert.Empty((await store.Roles.LoadMemberPermissionInputsAsync(organizationB, aliceId).ConfigureAwait(true)).Assignments);

        OrganizationRoleDefinition customA = (await store.Roles.UpsertOrganizationRoleAsync(
            organizationA,
            new OrganizationRoleDefinition
            {
                Id = new RoleId(Guid.CreateVersion7()),
                OrganizationId = organizationA,
                Slug = "support-lead",
                DisplayName = "Support Lead",
                Priority = 120,
                AuthorityTier = PermissionLevel.USER,
                IsSystem = false,
                Permissions = ["chat.*", "omnichannel.assign"],
                Inherits = ["omni-agent"],
                CreatedAt = now,
            },
            new AuditLogEntry
            {
                OrganizationId = organizationA,
                Id = Guid.CreateVersion7(),
                Action = AuditAction.CustomRoleUpserted,
                CreatedAt = now,
            }, null).ConfigureAwait(true)).Saved!;

        DateTimeOffset expiresAt = now.AddHours(2);
        SetMemberRolesOutcome rolesOutcome = await store.Roles.SetMemberRolesAsync(
            organizationA,
            aliceId,
            [new MemberRoleAssignment(customA.Id, expiresAt)],
            keepsPermanentOwnerRole: true,
            now,
            new AuditLogEntry
            {
                OrganizationId = organizationA,
                Id = Guid.CreateVersion7(),
                TargetMemberId = aliceId,
                Action = AuditAction.MemberRolesUpdated,
                CreatedAt = now,
            }, basedOn: null, null).ConfigureAwait(true);
        Assert.Equal(MemberMutationStatus.Applied, rolesOutcome.Status);
        int epoch = rolesOutcome.PermissionEpoch;
        Assert.Equal(2, epoch);

        IReadOnlyList<MemberAssignedRole> aliceRoles = (await store.Roles.LoadMemberPermissionInputsAsync(organizationA, aliceId).ConfigureAwait(true)).Assignments;
        _ = Assert.Single(aliceRoles);
        Assert.Equal("support-lead", aliceRoles[0].Role.Slug);
        Assert.Equal(["omni-agent"], aliceRoles[0].Role.Inherits);
        Assert.Equal(expiresAt, aliceRoles[0].ExpiresAtUtc);

        IReadOnlyList<MemberId> liveHolders = await store.Roles.ListMembersByRolesAsync(organizationA, [customA.Id], now.AddHours(1)).ConfigureAwait(true);
        _ = Assert.Single(liveHolders);
        Assert.Empty(await store.Roles.ListMembersByRolesAsync(organizationA, [customA.Id], now.AddHours(2)).ConfigureAwait(true));
    }
}
