// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Server.TestDoubles.Identity;
using Nx.Application.Tests.Fixtures;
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
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Identity.Members;

[Trait("Category", "Integration")]
public sealed class MemberAdminStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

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
    public async Task ListMembersForAdmin_ReturnsDisabledMembersWithRoleSlugs()
    {
        Seeded s = await this.SeedAsync("ma-list").ConfigureAwait(true);
        MemberId target = await s.AddMemberAsync("zed@x.vn", "Zed", SystemRoleCatalog.SupervisorSlug, SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        _ = await s.AddSessionAsync(target, s_now.AddDays(30), s_now.AddDays(90)).ConfigureAwait(true);
        _ = await s.AddSessionAsync(target, s_now.AddDays(-1), s_now.AddDays(90)).ConfigureAwait(true);

        MemberMutationOutcome disabled = await s.Store.Administration.DisableMemberAsync(
            s.Organization,
            target,
            SessionRevokeReason.AccountDisabled,
            s_now,
            AuditLogEntry.Create(s.Organization, s.Owner, AuditAction.MemberDisabled, s_now, targetMemberId: target)).ConfigureAwait(true);
        Assert.Equal(MemberMutationStatus.Applied, disabled.Status);

        IReadOnlyList<AdminMemberRow> rows = await s.Store.Members.ListMembersForAdminAsync(s.Organization, s_now).ConfigureAwait(true);

        AdminMemberRow row = Assert.Single(rows, r => r.Id == target);
        Assert.Equal(MemberStatus.Disabled, row.Status);
        Assert.Equal([SystemRoleCatalog.SupervisorSlug, SystemRoleCatalog.MemberSlug], row.RoleGrants.Select(static g => g.Slug));
        Assert.Equal(0, row.ActiveSessionCount);
        AdminMemberRow owner = Assert.Single(rows, r => r.Id == s.Owner);
        Assert.Equal(MemberStatus.Active, owner.Status);
        Assert.Equal([SystemRoleCatalog.OwnerSlug], owner.RoleGrants.Select(static g => g.Slug));
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public async Task ListMembersForAdmin_LastSeenIsTheNewestOfSignInAndSessionUse()
    {
        Seeded s = await this.SeedAsync("ma-seen").ConfigureAwait(true);
        Seeded other = await this.SeedAsync("ma-seen-other").ConfigureAwait(true);
        DateTimeOffset longAgo = s_now.AddDays(-100);
        DateTimeOffset yesterday = s_now.AddDays(-1);
        MemberId open = await s.AddMemberAsync("open@x.vn", "Open", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberId ended = await s.AddMemberAsync("ended@x.vn", "Ended", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberId signInOnly = await s.AddMemberAsync("sign-in@x.vn", "SignIn", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberId never = await s.AddMemberAsync("never@x.vn", "Never", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberId erased = await s.AddMemberAsync("erased@x.vn", "Erased", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberId abroad = await other.AddMemberAsync("abroad@x.vn", "Abroad", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        _ = await s.AddSessionAsync(open, s_now.AddDays(30), s_now.AddDays(90), yesterday).ConfigureAwait(true);
        _ = await s.AddSessionAsync(ended, s_now.AddDays(-1), s_now.AddDays(90), yesterday).ConfigureAwait(true);
        _ = await s.AddSessionAsync(ended, s_now.AddDays(-1), s_now.AddDays(90), longAgo).ConfigureAwait(true);
        _ = await s.AddSessionAsync(signInOnly, s_now.AddDays(-1), s_now.AddDays(90), longAgo).ConfigureAwait(true);
        _ = await s.AddSessionAsync(erased, s_now.AddDays(30), s_now.AddDays(90), yesterday).ConfigureAwait(true);
        _ = await other.AddSessionAsync(abroad, s_now.AddDays(30), s_now.AddDays(90), yesterday).ConfigureAwait(true);
        await this.ExecuteAsync("UPDATE member SET last_seen_at = $2 WHERE id = ANY($1)", new[] { open.Value, ended.Value }, longAgo).ConfigureAwait(true);
        await this.ExecuteAsync("UPDATE member SET last_seen_at = $2 WHERE id = ANY($1)", new[] { signInOnly.Value }, yesterday).ConfigureAwait(true);
        await this.ExecuteAsync("UPDATE member SET erased_at = $2, last_seen_at = NULL WHERE id = ANY($1)", new[] { erased.Value }, s_now).ConfigureAwait(true);

        IReadOnlyList<AdminMemberRow> rows = await s.Store.Members.ListMembersForAdminAsync(s.Organization, s_now).ConfigureAwait(true);

        (DateTimeOffset?, int) Of(MemberId id)
        {
            AdminMemberRow row = Assert.Single(rows, r => r.Id == id);
            return (row.LastSeenAt, row.ActiveSessionCount);
        }

        Assert.Equal((yesterday, 1), Of(open));
        Assert.Equal((yesterday, 0), Of(ended));
        Assert.Equal((yesterday, 0), Of(signInOnly));
        Assert.Equal((null, 0), Of(never));
        Assert.Equal((null, 1), Of(erased));
        Assert.DoesNotContain(rows, r => r.Id == abroad);
        await PostgresPlan.AssertReadOnceAsync(
            _adminDataSource!, MemberSql.ListMembersForAdmin, "device_session", s.Organization.Value, s_now, 5000, DBNull.Value).ConfigureAwait(true);
    }

    private async Task ExecuteAsync(string sql, params object[] parameters)
    {
        using NpgsqlCommand command = _adminDataSource!.CreateCommand(sql);
        foreach (object parameter in parameters)
        {
            _ = command.Parameters.AddWithValue(parameter);
        }

        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task SetMemberDisabled_OtherOrganizationTarget_ChangesNothing()
    {
        Seeded a = await this.SeedAsync("ma-iso-a").ConfigureAwait(true);
        Seeded b = await this.SeedAsync("ma-iso-b").ConfigureAwait(true);
        MemberId victim = await b.AddMemberAsync("victim@x.vn", "Victim", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        DeviceSessionId victimSession = await b.AddSessionAsync(victim, s_now.AddDays(30), s_now.AddDays(90)).ConfigureAwait(true);

        MemberMutationOutcome outcome = await a.Store.Administration.DisableMemberAsync(
            a.Organization,
            victim,
            SessionRevokeReason.AccountDisabled,
            s_now,
            AuditLogEntry.Create(a.Organization, a.Owner, AuditAction.MemberDisabled, s_now, targetMemberId: victim)).ConfigureAwait(true);

        Assert.Equal(MemberMutationStatus.NotFound, outcome.Status);
        MemberRecord? unchanged = await b.Store.Members.GetMemberAsync(b.Organization, victim).ConfigureAwait(true);
        Assert.Equal(MemberStatus.Active, unchanged!.Status);
        DeviceSessionRecord? session = await b.Store.Sessions.GetDeviceSessionAsync(b.Organization, victimSession).ConfigureAwait(true);
        Assert.Null(session!.RevokedAt);
        Assert.Empty(await a.Store.Audit.ListAuditEntriesAsync(a.Organization, new AuditLogQuery { Actions = [AuditAction.MemberDisabled], Limit = 10 }).ConfigureAwait(true));
        Assert.Empty(await b.Store.Audit.ListAuditEntriesAsync(b.Organization, new AuditLogQuery { Actions = [AuditAction.MemberDisabled], Limit = 10 }).ConfigureAwait(true));
    }

    [Fact]
    public async Task DisableMember_LastActiveOwner_ReturnsConflictAndWritesNothing()
    {
        Seeded s = await this.SeedAsync("ma-owner").ConfigureAwait(true);

        MemberMutationOutcome outcome = await s.Store.Administration.DisableMemberAsync(
            s.Organization,
            s.Owner,
            SessionRevokeReason.AccountDisabled,
            s_now,
            AuditLogEntry.Create(s.Organization, s.Owner, AuditAction.MemberDisabled, s_now, targetMemberId: s.Owner)).ConfigureAwait(true);

        Assert.Equal(MemberMutationStatus.Conflict, outcome.Status);
        MemberRecord? owner = await s.Store.Members.GetMemberAsync(s.Organization, s.Owner).ConfigureAwait(true);
        Assert.Equal(MemberStatus.Active, owner!.Status);
        Assert.Empty(await s.Store.Audit.ListAuditEntriesAsync(s.Organization, new AuditLogQuery { Actions = [AuditAction.MemberDisabled], Limit = 10 }).ConfigureAwait(true));
    }

    [Fact]
    public async Task ListDeviceSessions_ExcludesRevokedAndExpired()
    {
        Seeded s = await this.SeedAsync("ma-sessions").ConfigureAwait(true);
        MemberId member = await s.AddMemberAsync("dev@x.vn", "Dev", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        DeviceSessionId live = await s.AddSessionAsync(member, s_now.AddDays(30), s_now.AddDays(90), s_now.AddMinutes(-5)).ConfigureAwait(true);
        DeviceSessionId newest = await s.AddSessionAsync(member, s_now.AddDays(30), s_now.AddDays(90), s_now.AddMinutes(-1)).ConfigureAwait(true);
        DeviceSessionId revoked = await s.AddSessionAsync(member, s_now.AddDays(30), s_now.AddDays(90)).ConfigureAwait(true);
        _ = await s.AddSessionAsync(member, s_now.AddDays(-1), s_now.AddDays(90)).ConfigureAwait(true);
        _ = await s.AddSessionAsync(member, s_now.AddDays(30), s_now.AddDays(-1)).ConfigureAwait(true);
        Assert.True(await s.Store.Sessions.RevokeDeviceSessionAsync(
            s.Organization,
            revoked,
            member,
            SessionRevokeReason.AdminRevoked,
            s_now,
            AuditLogEntry.Create(s.Organization, s.Owner, AuditAction.SessionRevoked, s_now, targetMemberId: member, targetSessionId: revoked)).ConfigureAwait(true));

        IReadOnlyList<DeviceSessionRecord> sessions = await s.Store.Sessions
            .ListActiveDeviceSessionsAsync(s.Organization, member, s_now, 100)
            .ConfigureAwait(true);

        Assert.Equal([newest, live], [.. sessions.Select(static x => x.Id)]);
    }

    private async Task<Seeded> SeedAsync(string slug)
    {
        PostgresIdentityStores store = new(_runtimeDataSource!);
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId owner = MemberId.NewVersion7();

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
        Seeded seeded = new(store, organization, owner, roles);
        await seeded.CreateMemberAsync(owner, $"{slug}-owner@x.vn", "Owner", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        return seeded;
    }

    private sealed class Seeded(PostgresIdentityStores store, OrganizationId organization, MemberId owner, IReadOnlyList<OrganizationRoleDefinition> roles)
    {
        public PostgresIdentityStores Store { get; } = store;

        public OrganizationId Organization { get; } = organization;

        public MemberId Owner { get; } = owner;

        public async Task<MemberId> AddMemberAsync(string email, string name, params string[] roleSlugs)
        {
            MemberId id = MemberId.NewVersion7();
            await this.CreateMemberAsync(id, email, name, roleSlugs).ConfigureAwait(false);
            return id;
        }

        public async Task CreateMemberAsync(MemberId id, string email, string name, params string[] roleSlugs)
        {
            List<MemberRoleAssignment> assignments = [];
            for (int i = 0; i < roleSlugs.Length; i++)
            {
                assignments.Add(new MemberRoleAssignment(roles.Single(r => r.Slug == roleSlugs[i]).Id, null));
            }

            await this.Store.Credentials.CreateProvisionedMemberAsync(
                this.Organization,
                new MemberRecord
                {
                    OrganizationId = this.Organization,
                    Id = id,
                    DisplayName = name,
                    EmailNormalized = email,
                    Role = OrganizationRole.Member,
                    Status = MemberStatus.Active,
                    PasswordHash = "hash",
                    CreatedAt = s_now,
                },
                assignments,
                AuditLogEntry.Create(this.Organization, null, AuditAction.MemberProvisioned, s_now, targetMemberId: id)).ConfigureAwait(false);
        }

        public async Task<DeviceSessionId> AddSessionAsync(
            MemberId member,
            DateTimeOffset idleExpiresAt,
            DateTimeOffset absoluteExpiresAt,
            DateTimeOffset? lastSeenAt = null)
        {
            DeviceSessionId id = DeviceSessionId.NewVersion7();
            _ = await this.Store.Sessions.CompletePasswordSignInAsync(
                this.Organization,
                (await this.Store.Members.GetMemberAsync(this.Organization, member).ConfigureAwait(false))!,
                new DeviceSessionRecord
                {
                    OrganizationId = this.Organization,
                    Id = id,
                    MemberId = member,
                    DeviceId = Guid.NewGuid(),
                    DeviceName = "Device",
                    TokenHash = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32),
                    CreatedAt = s_now.AddDays(-2),
                    LastSeenAt = lastSeenAt ?? s_now.AddDays(-2),
                    IdleExpiresAt = idleExpiresAt,
                    AbsoluteExpiresAt = absoluteExpiresAt,
                },
                AuditLogEntry.Create(this.Organization, member, AuditAction.PasswordSignInSucceeded, s_now, targetMemberId: member), [], static _ => throw new InvalidOperationException("No device limit is set.")).ConfigureAwait(false);
            return id;
        }
    }
}
