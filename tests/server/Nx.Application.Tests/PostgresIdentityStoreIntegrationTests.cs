// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Security;
using Npgsql;
using Nx.Application.Identity;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class PostgresIdentityStoreIntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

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

        OrganizationId orgA = OrganizationId.NewVersion7();
        OrganizationId orgB = OrganizationId.NewVersion7();
        MemberId memberA = MemberId.NewVersion7();
        MemberId memberB = MemberId.NewVersion7();

        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = orgA,
            Slug = "pg-a",
            Name = "PG Org A",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(true);

        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = orgB,
            Slug = "pg-b",
            Name = "PG Org B",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(true);

        IReadOnlyList<OrganizationRoleDefinition> rolesAInit = SystemRoleCatalog.CreateSystemRoles(orgA, now);
        IReadOnlyList<OrganizationRoleDefinition> rolesBInit = SystemRoleCatalog.CreateSystemRoles(orgB, now);
        await store.Roles.EnsureSystemRolesSeededAsync(orgA, rolesAInit).ConfigureAwait(true);
        await store.Roles.EnsureSystemRolesSeededAsync(orgB, rolesBInit).ConfigureAwait(true);
        RoleId adminRoleA = rolesAInit[1].Id;
        RoleId memberRoleB = rolesBInit[2].Id;

        await store.Credentials.CreateProvisionedMemberAsync(
            orgA,
            new MemberRecord
            {
                OrganizationId = orgA,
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
                OrganizationId = orgA,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberA,
                TargetMemberId = memberA,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).ConfigureAwait(true);

        await store.Credentials.CreateProvisionedMemberAsync(
            orgB,
            new MemberRecord
            {
                OrganizationId = orgB,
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
                OrganizationId = orgB,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberB,
                TargetMemberId = memberB,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).ConfigureAwait(true);

        // Org A cannot read Org B's member even when passing Org B's IDs!
        Assert.Null(await store.Members.GetMemberAsync(orgA, memberB).ConfigureAwait(true));
        Assert.Null(await store.Members.FindMemberByEmailAsync(orgA, "b@b.vn").ConfigureAwait(true));

        (_, byte[] hashB1) = SessionToken.Mint();
        DeviceSessionId sessionBId = DeviceSessionId.NewVersion7();
        _ = await store.Sessions.CompletePasswordSignInAsync(
            orgB,
            memberB,
            activateMember: false,
            new DeviceSessionRecord
            {
                OrganizationId = orgB,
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
                OrganizationId = orgB,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberB,
                TargetMemberId = memberB,
                TargetSessionId = sessionBId,
                Action = AuditAction.PasswordSignInSucceeded,
                CreatedAt = now,
            }).ConfigureAwait(true);

        // Org A cannot read, revoke, or see audit logs for Org B's session.
        Assert.Null(await store.Sessions.GetDeviceSessionAsync(orgA, sessionBId).ConfigureAwait(true));
        IReadOnlyList<AuditLogListItem> orgAAudits = await store.Audit.ListAuditLogAsync(orgA, new AuditLogQuery { Limit = 50 }).ConfigureAwait(true);
        Assert.DoesNotContain(orgAAudits, a => a.Entry.TargetMemberId == memberB);
        bool crossRevoke = await store.Sessions.RevokeDeviceSessionAsync(
            orgA,
            sessionBId,
            null,
            SessionRevokeReason.AdminRevoked,
            now,
            new AuditLogEntry
            {
                OrganizationId = orgA,
                Id = Guid.CreateVersion7(),
                Action = AuditAction.SessionRevoked,
                CreatedAt = now,
            }).ConfigureAwait(true);
        Assert.False(crossRevoke);

        // Org B rotation keeps lookup table working for active and previous tokens.
        (_, byte[] hashB2) = SessionToken.Mint();
        DeviceSessionRecord? rotated = await store.Sessions.RotateDeviceSessionTokenAsync(
            orgB,
            sessionBId,
            hashB1,
            hashB2,
            now.AddSeconds(60),
            now.AddSeconds(1),
            now.AddDays(30)).ConfigureAwait(true);
        Assert.NotNull(rotated);
        _ = Assert.NotNull(await store.Sessions.ResolveSessionByTokenHashAsync(hashB1).ConfigureAwait(true));
        _ = Assert.NotNull(await store.Sessions.ResolveSessionByTokenHashAsync(hashB2).ConfigureAwait(true));

        IReadOnlyList<AuditLogListItem> orgBAudits = await store.Audit.ListAuditLogAsync(orgB, new AuditLogQuery { Limit = 50 }).ConfigureAwait(true);
        Assert.Equal(2, orgBAudits.Count);
    }

    [Fact]
    public async Task StandaloneAuthAndRbac_RolesAndMembersAreTenantIsolated()
    {
        PostgresIdentityStores store = new(_runtimeDataSource!);
        DateTimeOffset now = new(2026, 12, 17, 13, 0, 0, TimeSpan.Zero);

        OrganizationId orgA = OrganizationId.NewVersion7();
        OrganizationId orgB = OrganizationId.NewVersion7();

        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = orgA,
            Slug = "rbac-org-a",
            Name = "RBAC Org A",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(true);

        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = orgB,
            Slug = "rbac-org-b",
            Name = "RBAC Org B",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(true);

        OrganizationRecord? bySlug = await store.Organizations.GetOrganizationBySlugAsync("RBAC-ORG-A").ConfigureAwait(true);
        Assert.NotNull(bySlug);
        Assert.Equal(orgA, bySlug.Id);

        IReadOnlyList<OrganizationRoleDefinition> systemRolesA = SystemRoleCatalog.CreateSystemRoles(orgA, now);
        await store.Roles.EnsureSystemRolesSeededAsync(orgA, systemRolesA).ConfigureAwait(true);

        IReadOnlyList<OrganizationRoleDefinition> rolesA = await store.Roles.ListOrganizationRolesAsync(orgA).ConfigureAwait(true);
        IReadOnlyList<OrganizationRoleDefinition> rolesB = await store.Roles.ListOrganizationRolesAsync(orgB).ConfigureAwait(true);
        Assert.Equal(8, rolesA.Count);
        Assert.Empty(rolesB);

        RoleId memberRoleA = rolesA[0].Id;
        MemberId aliceId = MemberId.NewVersion7();
        await store.Credentials.CreateProvisionedMemberAsync(
            orgA,
            new MemberRecord
            {
                OrganizationId = orgA,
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
                OrganizationId = orgA,
                Id = Guid.CreateVersion7(),
                TargetMemberId = aliceId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).ConfigureAwait(true);

        Assert.NotNull(await store.Members.FindMemberByEmailAsync(orgA, "alice@a.vn").ConfigureAwait(true));
        Assert.Null(await store.Members.FindMemberByEmailAsync(orgB, "alice@a.vn").ConfigureAwait(true));
        Assert.Empty(await store.Roles.ListMemberRoleAssignmentsAsync(orgB, aliceId).ConfigureAwait(true));

        OrganizationRoleDefinition customA = await store.Roles.UpsertOrganizationRoleAsync(
            orgA,
            new OrganizationRoleDefinition
            {
                Id = new RoleId(Guid.CreateVersion7()),
                OrganizationId = orgA,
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
                OrganizationId = orgA,
                Id = Guid.CreateVersion7(),
                Action = AuditAction.CustomRoleUpserted,
                CreatedAt = now,
            }).ConfigureAwait(true);

        DateTimeOffset expiresAt = now.AddHours(2);
        SetMemberRolesOutcome rolesOutcome = await store.Roles.SetMemberRolesAsync(
            orgA,
            aliceId,
            [new MemberRoleAssignment(customA.Id, expiresAt)],
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            keepsOwnerRole: true,
            now,
            new AuditLogEntry
            {
                OrganizationId = orgA,
                Id = Guid.CreateVersion7(),
                TargetMemberId = aliceId,
                Action = AuditAction.MemberRolesUpdated,
                CreatedAt = now,
            }).ConfigureAwait(true);
        Assert.Equal(MemberMutationStatus.Applied, rolesOutcome.Status);
        int epoch = rolesOutcome.PermissionEpoch;
        Assert.Equal(2, epoch);

        IReadOnlyList<MemberAssignedRole> aliceRoles = await store.Roles.ListMemberRoleAssignmentsAsync(orgA, aliceId).ConfigureAwait(true);
        _ = Assert.Single(aliceRoles);
        Assert.Equal("support-lead", aliceRoles[0].Role.Slug);
        Assert.Equal(["omni-agent"], aliceRoles[0].Role.Inherits);
        Assert.Equal(expiresAt, aliceRoles[0].ExpiresAtUtc);

        IReadOnlyList<MemberId> liveHolders = await store.Roles.ListMembersByRolesAsync(orgA, [customA.Id], now.AddHours(1)).ConfigureAwait(true);
        _ = Assert.Single(liveHolders);
        Assert.Empty(await store.Roles.ListMembersByRolesAsync(orgA, [customA.Id], now.AddHours(2)).ConfigureAwait(true));
    }
}
