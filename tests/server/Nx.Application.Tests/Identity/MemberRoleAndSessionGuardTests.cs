// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity;

public sealed class MemberRoleAndSessionGuardTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    // ---- F9: last-owner guard on role changes ----

    [Fact]
    public async Task SetMemberRoles_SoleOwnerAssignsSelfMember_ReturnsConflict_AndSessionsStayConnected()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);

        OpStatus status = await h.Rbac.SetMemberRolesAsync(h.Owner, h.Owner.MemberId, [SystemRoleCatalog.MemberSlug]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Empty(h.Realtime.PermissionUpdates);
        Assert.Empty(h.Realtime.Disconnected);
        Assert.Empty(await h.AuditsAsync(AuditAction.MemberRolesUpdated).ConfigureAwait(true));
        IReadOnlyList<MemberAssignedRole> roles = (await h.Store.LoadMemberPermissionInputsAsync(h.Owner.OrganizationId, h.Owner.MemberId).ConfigureAwait(true)).Assignments;
        Assert.Equal(SystemRoleCatalog.OwnerSlug, Assert.Single(roles).Role.Slug);
    }

    [Fact]
    public async Task SetMemberRoles_OwnerKeepsOwnerRoleAmongOthers_Succeeds()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);

        OpStatus status = await h.Rbac
            .SetMemberRolesAsync(h.Owner, h.Owner.MemberId, [SystemRoleCatalog.OwnerSlug, SystemRoleCatalog.AdminSlug])
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = Assert.Single(h.Realtime.PermissionUpdates);
        _ = Assert.Single(await h.AuditsAsync(AuditAction.MemberRolesUpdated).ConfigureAwait(true));
    }

    // ---- F10: RevokeDeviceSessionAsync ----

    [Fact]
    public async Task RevokeDeviceSession_MismatchedTargetMember_ReturnsNotFound_NothingRevokedNoAudit()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        MemberId alice = await h.AddMemberAsync("alice@guards.vn", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberId bob = await h.AddMemberAsync("bob@guards.vn", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        DeviceSessionId aliceSession = await h.AddSessionAsync(alice).ConfigureAwait(true);

        OpStatus status = await h.Sessions.RevokeDeviceSessionAsync(h.Owner, bob, aliceSession).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Null((await h.Store.GetDeviceSessionAsync(h.Owner.OrganizationId, aliceSession).ConfigureAwait(true))!.RevokedAt);
        Assert.Empty(await h.AuditsAsync(AuditAction.SessionRevoked).ConfigureAwait(true));
        Assert.Empty(h.Realtime.Disconnected);
    }

    [Fact]
    public async Task RevokeDeviceSession_AdminRevokesMemberSession_AuditNamesTheSessionOwner_AndDisconnectsThatMember()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        MemberId admin = await h.AddMemberAsync("admin@guards.vn", SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        MemberId member = await h.AddMemberAsync("member@guards.vn", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        DeviceSessionId session = await h.AddSessionAsync(member).ConfigureAwait(true);
        RequestContext adminContext = await h.ContextForAsync(admin, SystemRoleCatalog.AdminSlug).ConfigureAwait(true);

        OpStatus status = await h.Sessions.RevokeDeviceSessionAsync(adminContext, member, session).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(SessionRevokeReason.AdminRevoked, (await h.Store.GetDeviceSessionAsync(h.Owner.OrganizationId, session).ConfigureAwait(true))!.RevokeReason);
        Assert.Contains((h.Owner.OrganizationId, member, session, SessionRevokeReason.AdminRevoked), h.Realtime.Disconnected);
        AuditLogListItem audit = Assert.Single(await h.AuditsAsync(AuditAction.SessionRevoked).ConfigureAwait(true));
        Assert.Equal(member, audit.Entry.TargetMemberId);
        Assert.Equal(admin, audit.Entry.ActorMemberId);
    }

    [Fact]
    public async Task RevokeDeviceSession_CallerLowerPriorityThanOwner_ReturnsForbidden_SessionStaysActive()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await h.UpsertRoleAsync("revoker", 50, [Permissions.OrganizationSessionRevokeAny]).ConfigureAwait(true);
        MemberId revoker = await h.AddMemberAsync("revoker@guards.vn", "revoker").ConfigureAwait(true);
        MemberId admin = await h.AddMemberAsync("admin@guards.vn", SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        DeviceSessionId adminSession = await h.AddSessionAsync(admin).ConfigureAwait(true);
        RequestContext revokerContext = await h.ContextForAsync(revoker, "revoker").ConfigureAwait(true);

        OpStatus status = await h.Sessions.RevokeDeviceSessionAsync(revokerContext, admin, adminSession).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Null((await h.Store.GetDeviceSessionAsync(h.Owner.OrganizationId, adminSession).ConfigureAwait(true))!.RevokedAt);
        Assert.Empty(await h.AuditsAsync(AuditAction.SessionRevoked).ConfigureAwait(true));
        Assert.Empty(h.Realtime.Disconnected);
    }

    [Fact]
    public async Task RevokeDeviceSession_TargetHoldsPermissionCallerLacks_ReturnsForbidden()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await h.UpsertRoleAsync("revoker", 150, [Permissions.OrganizationSessionRevokeAny]).ConfigureAwait(true);
        await h.UpsertRoleAsync("auditor", 10, [Permissions.ComplianceOverseeRead]).ConfigureAwait(true);
        MemberId revoker = await h.AddMemberAsync("revoker@guards.vn", "revoker").ConfigureAwait(true);
        MemberId auditor = await h.AddMemberAsync("auditor@guards.vn", "auditor").ConfigureAwait(true);
        DeviceSessionId auditorSession = await h.AddSessionAsync(auditor).ConfigureAwait(true);
        RequestContext revokerContext = await h.ContextForAsync(revoker, "revoker").ConfigureAwait(true);

        OpStatus status = await h.Sessions.RevokeDeviceSessionAsync(revokerContext, auditor, auditorSession).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Null((await h.Store.GetDeviceSessionAsync(h.Owner.OrganizationId, auditorSession).ConfigureAwait(true))!.RevokedAt);
        Assert.Empty(await h.AuditsAsync(AuditAction.SessionRevoked).ConfigureAwait(true));
    }

    [Fact]
    public async Task RevokeDeviceSession_EmptyTargetMemberOnSomeoneElsesSession_ReturnsNotFound()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        MemberId alice = await h.AddMemberAsync("alice@guards.vn", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        DeviceSessionId aliceSession = await h.AddSessionAsync(alice).ConfigureAwait(true);

        OpStatus status = await h.Sessions.RevokeDeviceSessionAsync(h.Owner, MemberId.Empty, aliceSession).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Null((await h.Store.GetDeviceSessionAsync(h.Owner.OrganizationId, aliceSession).ConfigureAwait(true))!.RevokedAt);
        Assert.Empty(await h.AuditsAsync(AuditAction.SessionRevoked).ConfigureAwait(true));
    }

    [Fact]
    public async Task RevokeDeviceSession_SelfWithEmptyTarget_StillWorks()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        MemberId alice = await h.AddMemberAsync("alice@guards.vn", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        DeviceSessionId session = await h.AddSessionAsync(alice).ConfigureAwait(true);
        RequestContext aliceContext = await h.ContextForAsync(alice, SystemRoleCatalog.MemberSlug).ConfigureAwait(true);

        OpStatus status = await h.Sessions.RevokeDeviceSessionAsync(aliceContext, MemberId.Empty, session).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        DateTimeOffset? revokedAt = (await h.Store.GetDeviceSessionAsync(h.Owner.OrganizationId, session).ConfigureAwait(true))!.RevokedAt;
        _ = Assert.NotNull(revokedAt);
        Assert.Contains((h.Owner.OrganizationId, alice, session, SessionRevokeReason.AdminRevoked), h.Realtime.Disconnected);
    }

    // ---- Caps ----

    [Fact]
    public async Task SetMemberRoles_MoreThanSixteenSlugs_ReturnsInvalid()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        MemberId target = await h.AddMemberAsync("target@guards.vn", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        List<string> slugs = await h.CreateRolesAsync(RoleAuthorizationPolicy.MaxRolesPerMember + 1).ConfigureAwait(true);

        OpStatus status = await h.Rbac.SetMemberRolesAsync(h.Owner, target, slugs).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Empty(h.Realtime.PermissionUpdates);
    }

    [Fact]
    public async Task SetMemberRoles_Exactly16Slugs_PassesTheCapCheck()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        MemberId target = await h.AddMemberAsync("target@guards.vn", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        List<string> slugs = await h.CreateRolesAsync(RoleAuthorizationPolicy.MaxRolesPerMember).ConfigureAwait(true);

        OpStatus status = await h.Rbac.SetMemberRolesAsync(h.Owner, target, slugs).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
    }

    [Fact]
    public async Task UpsertOrganizationRole_MoreThan256Permissions_ReturnsInvalid()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);

        UpsertOrganizationRoleOutcome outcome = await h.Rbac.UpsertOrganizationRoleAsync(
            h.Owner,
            new UpsertOrganizationRoleCommand
            {
                Slug = "too-many-perms",
                DisplayName = "Too many",
                Priority = 10,
                Permissions = [.. Enumerable.Repeat(Permissions.ChatMessagePost, RoleAuthorizationPolicy.MaxCustomRolePermissions + 1)],
            }).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, outcome.Status);
    }

    [Fact]
    public async Task UpsertOrganizationRole_Exactly256Permissions_PassesTheCapCheck()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);

        // Fewer than 256 distinct nodes exist; a repeat is accepted and counts toward the cap as sent, so the boundary uses repeats.
        UpsertOrganizationRoleOutcome outcome = await h.Rbac.UpsertOrganizationRoleAsync(
            h.Owner,
            new UpsertOrganizationRoleCommand
            {
                Slug = "max-perms",
                DisplayName = "Max",
                Priority = 10,
                Permissions = [.. Enumerable.Repeat(Permissions.ChatMessagePost, RoleAuthorizationPolicy.MaxCustomRolePermissions)],
            }).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal([Permissions.ChatMessagePost], (await h.RoleAsync("max-perms").ConfigureAwait(true)).Permissions);
        AuditLogEntry audit = Assert.Single(h.Store.AuditEntriesSnapshot(), static a => a.Action == AuditAction.CustomRoleUpserted);
        Assert.Equal(2, audit.DetailJson!.Split(Permissions.ChatMessagePost).Length);
    }

    [Fact]
    public async Task UpsertOrganizationRole_RepeatedPermissions_AreStoredOnceInTheOrderFirstSent()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);

        OpStatus status = (await h.SaveRoleAsync(
            "repeats",
            [Permissions.ChatMessagePost, Permissions.ChatMentionAll, $" {Permissions.ChatMessagePost.ToUpperInvariant()} "]).ConfigureAwait(true)).Status;

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal([Permissions.ChatMessagePost, Permissions.ChatMentionAll], (await h.RoleAsync("repeats").ConfigureAwait(true)).Permissions);
    }

    [Fact]
    public async Task UpsertOrganizationRole_PastTheCustomRoleLimit_IsAConflict_AndNothingIsWritten()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        _ = await h.CreateRolesAsync(RoleAuthorizationPolicy.MaxCustomRoles - 1).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, (await h.SaveRoleAsync("last-that-fits", [Permissions.ChatMessagePost]).ConfigureAwait(true)).Status);
        int audits = h.Store.AuditEntriesSnapshot().Count;

        OpStatus status = (await h.SaveRoleAsync("one-too-many", [Permissions.ChatMessagePost]).ConfigureAwait(true)).Status;

        Assert.Equal(OpStatus.Conflict, status);
        IReadOnlyList<OrganizationRoleDefinition> roles = await h.Store.ListOrganizationRolesAsync(h.Owner.OrganizationId).ConfigureAwait(true);
        Assert.Equal(RoleAuthorizationPolicy.MaxCustomRoles, roles.Count(static r => !r.IsSystem));
        Assert.DoesNotContain(roles, static r => r.Slug == "one-too-many");
        Assert.Equal(audits, h.Store.AuditEntriesSnapshot().Count);
    }

    [Fact]
    public async Task UpsertOrganizationRole_AboveTheCustomRoleLimit_StillChangesARoleThatExists()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        List<string> slugs = await h.CreateRolesAsync(RoleAuthorizationPolicy.MaxCustomRoles + 1).ConfigureAwait(true);
        OrganizationRoleDefinition existing = await h.RoleAsync(slugs[0]).ConfigureAwait(true);

        OpStatus status = (await h.SaveRoleAsync(slugs[0], [Permissions.ChatMentionAll], existing.Revision).ConfigureAwait(true)).Status;

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal([Permissions.ChatMentionAll], (await h.RoleAsync(slugs[0]).ConfigureAwait(true)).Permissions);
    }

    [Fact]
    public async Task UpsertOrganizationRole_AfterADeletionAtTheCustomRoleLimit_CreatesAgain()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        List<string> slugs = await h.CreateRolesAsync(RoleAuthorizationPolicy.MaxCustomRoles).ConfigureAwait(true);
        OrganizationRoleDefinition doomed = await h.RoleAsync(slugs[0]).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await h.Rbac.DeleteOrganizationRoleAsync(h.Owner, doomed.Slug, doomed.Revision).ConfigureAwait(true));

        OpStatus status = (await h.SaveRoleAsync("in-its-place", [Permissions.ChatMessagePost]).ConfigureAwait(true)).Status;

        Assert.Equal(OpStatus.Ok, status);
    }

    [Fact]
    public async Task UpsertOrganizationRole_MoreThan16Inherits_ReturnsInvalid()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        List<string> parents = await h.CreateRolesAsync(RoleAuthorizationPolicy.MaxCustomRoleInherits + 1).ConfigureAwait(true);

        UpsertOrganizationRoleOutcome outcome = await h.Rbac.UpsertOrganizationRoleAsync(
            h.Owner,
            new UpsertOrganizationRoleCommand
            {
                Slug = "too-many-parents",
                DisplayName = "Too many parents",
                Priority = 10,
                Permissions = [Permissions.ChatMessagePost],
                Inherits = parents,
            }).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, outcome.Status);
    }

    private sealed class Harness
    {
        private Harness(
            InMemoryIdentityStore store,
            OrganizationRbacService rbac,
            IdentitySessionService sessions,
            RecordingRealtimeControl realtime,
            RequestContext owner)
        {
            this.Store = store;
            this.Rbac = rbac;
            this.Sessions = sessions;
            this.Realtime = realtime;
            this.Owner = owner;
        }

        public InMemoryIdentityStore Store { get; }

        public OrganizationRbacService Rbac { get; }

        public IdentitySessionService Sessions { get; }

        public RecordingRealtimeControl Realtime { get; }

        public RequestContext Owner { get; }

        public static async Task<Harness> CreateAsync()
        {
            TestPbkdf2Config.EnsureFastIterations();
            FakeTimeProvider time = new(s_now);
            InMemoryIdentityStore store = new();
            RecordingRealtimeControl realtime = new();
            (OrganizationId organizationId, MemberId ownerId) = await new ServerBootstrapService(store, store, store, store, time).BootstrapAsync(
                new BootstrapOrganizationCommand
                {
                    OrganizationSlug = "guards-organization",
                    OrganizationName = "Guards Organization",
                    OwnerEmail = "owner@guards.vn",
                    OwnerDisplayName = "Owner",
                    OwnerPassword = "Owner-Password-123!",
                }).ConfigureAwait(false);

            MemberPermissionResolver resolver = new(store, store, store, realtime, time);
            OrganizationRbacService rbac = new(store, store, resolver, realtime, time);
            IdentitySessionService sessions = new(
                store,
                store,
                store,
                new ConnectionAuthThrottle(),
                resolver,
                realtime,
                time,
                NullLogger<IdentitySessionService>.Instance, new InMemoryPushDeviceRegistry(), store);

            Harness probe = new(store, rbac, sessions, realtime, default);
            RequestContext owner = await probe.ContextForAsync(organizationId, ownerId, SystemRoleCatalog.OwnerSlug).ConfigureAwait(false);
            return new Harness(store, rbac, sessions, realtime, owner);
        }

        public Task<RequestContext> ContextForAsync(MemberId memberId, string roleSlug)
            => this.ContextForAsync(this.Owner.OrganizationId, memberId, roleSlug);

        public async Task<RequestContext> ContextForAsync(OrganizationId organizationId, MemberId memberId, string roleSlug)
        {
            IReadOnlyList<OrganizationRoleDefinition> roles = await this.Store.ListOrganizationRolesAsync(organizationId).ConfigureAwait(false);
            OrganizationRoleDefinition role = roles.Single(r => r.Slug == roleSlug);
            return new RequestContext(
                organizationId,
                memberId,
                DeviceSessionId.NewVersion7(),
                Guid.NewGuid(),
                OrganizationRole.Member,
                OrganizationCapabilities.None,
                EffectivePermissionSet.FromDefinitions([role]),
                1,
                1UL,
                CancellationToken.None);
        }

        public async Task UpsertRoleAsync(string slug, short priority, string[] permissions)
        {
            OrganizationId organizationId = this.Owner.OrganizationId;
            _ = await this.Store.UpsertOrganizationRoleAsync(
                organizationId,
                new OrganizationRoleDefinition
                {
                    Id = RoleId.NewVersion7(),
                    OrganizationId = organizationId,
                    Slug = slug,
                    DisplayName = slug,
                    Priority = priority,
                    AuthorityTier = Nalix.Abstractions.Security.PermissionLevel.USER,
                    Permissions = permissions,
                    CreatedAt = s_now,
                },
                AuditLogEntry.Create(organizationId, this.Owner.MemberId, AuditAction.CustomRoleUpserted, s_now), null).ConfigureAwait(false);
        }

        public Task<UpsertOrganizationRoleOutcome> SaveRoleAsync(string slug, string[] permissions, long baseRevision = 0)
            => this.Rbac.UpsertOrganizationRoleAsync(
                this.Owner,
                new UpsertOrganizationRoleCommand
                {
                    Slug = slug,
                    DisplayName = slug,
                    Priority = 10,
                    Permissions = permissions,
                    BaseRevision = baseRevision,
                });

        public async Task<OrganizationRoleDefinition> RoleAsync(string slug)
            => (await this.Store.ListOrganizationRolesAsync(this.Owner.OrganizationId).ConfigureAwait(false)).Single(r => r.Slug == slug);

        public async Task<List<string>> CreateRolesAsync(int count)
        {
            List<string> slugs = [];
            for (int i = 0; i < count; i++)
            {
                string slug = $"cap-role-{i:D2}";
                await this.UpsertRoleAsync(slug, 10, [Permissions.ChatMessagePost]).ConfigureAwait(false);
                slugs.Add(slug);
            }

            return slugs;
        }

        public async Task<MemberId> AddMemberAsync(string email, string roleSlug)
        {
            OrganizationId organizationId = this.Owner.OrganizationId;
            IReadOnlyList<OrganizationRoleDefinition> roles = await this.Store.ListOrganizationRolesAsync(organizationId).ConfigureAwait(false);
            RoleId roleId = roles.Single(r => r.Slug == roleSlug).Id;
            MemberId id = MemberId.NewVersion7();
            await this.Store.CreateProvisionedMemberAsync(
                organizationId,
                new MemberRecord
                {
                    OrganizationId = organizationId,
                    Id = id,
                    DisplayName = email,
                    EmailNormalized = email,
                    Role = OrganizationRole.Member,
                    Status = MemberStatus.Active,
                    PasswordHash = Pbkdf2.Encoded.Hash("Temp-Password-123!"),
                    CreatedAt = s_now,
                },
                [new MemberRoleAssignment(roleId, null)],
                AuditLogEntry.Create(organizationId, this.Owner.MemberId, AuditAction.MemberProvisioned, s_now, targetMemberId: id)).ConfigureAwait(false);
            return id;
        }

        public async Task<DeviceSessionId> AddSessionAsync(MemberId memberId)
        {
            OrganizationId organizationId = this.Owner.OrganizationId;
            DeviceSessionId sessionId = DeviceSessionId.NewVersion7();
            _ = await this.Store.CompletePasswordSignInAsync(
                organizationId,
                (await this.Store.GetMemberAsync(organizationId, memberId).ConfigureAwait(false))!,
                new DeviceSessionRecord
                {
                    OrganizationId = organizationId,
                    Id = sessionId,
                    MemberId = memberId,
                    DeviceId = Guid.NewGuid(),
                    DeviceName = "Test device",
                    TokenHash = RandomNumberGenerator.GetBytes(32),
                    CreatedAt = s_now,
                    LastSeenAt = s_now,
                    IdleExpiresAt = s_now.AddDays(30),
                    AbsoluteExpiresAt = s_now.AddDays(90),
                },
                AuditLogEntry.Create(organizationId, memberId, AuditAction.PasswordSignInSucceeded, s_now, targetMemberId: memberId), [], static _ => throw new InvalidOperationException("No device limit is set.")).ConfigureAwait(false);
            return sessionId;
        }

        public Task<IReadOnlyList<AuditLogListItem>> AuditsAsync(AuditAction action)
            => this.Store.ListAuditEntriesAsync(this.Owner.OrganizationId, new AuditLogQuery { Actions = [action], Limit = 50 });
    }

    private sealed class RecordingRealtimeControl : ISessionRealtimeControl
    {
        public List<(OrganizationId Organization, MemberId Member, DeviceSessionId Session, SessionRevokeReason Reason)> Disconnected { get; } = [];

        public List<(MemberId Member, int Epoch)> PermissionUpdates { get; } = [];

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
        {
            this.Disconnected.Add((organizationId, memberId, sessionId, reason));
            return Task.CompletedTask;
        }

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
        {
            this.PermissionUpdates.Add((memberId, permissionEpoch));
            return Task.CompletedTask;
        }
    }
}
