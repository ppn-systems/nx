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
using Nx.Abstractions.Identity;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

public sealed class MemberTargetAuthorityGuardTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    // ---- pure policy ----

    [Fact]
    public async Task CanActOn_OwnerOverAnyMember_IsTrue()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);

        Assert.True(RoleAuthorizationPolicy.CanActOnMemberPermissions(h.Owner.Permissions, await h.RoleSetAsync(SystemRoleCatalog.MemberSlug).ConfigureAwait(true)));
        Assert.True(RoleAuthorizationPolicy.CanActOnMemberPermissions(h.Owner.Permissions, await h.RoleSetAsync(SystemRoleCatalog.AdminSlug).ConfigureAwait(true)));
    }

    [Fact]
    public async Task CanActOn_AdminOverMember_IsTrue()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);

        Assert.True(RoleAuthorizationPolicy.CanActOnMemberPermissions(
            await h.RoleSetAsync(SystemRoleCatalog.AdminSlug).ConfigureAwait(true),
            await h.RoleSetAsync(SystemRoleCatalog.MemberSlug).ConfigureAwait(true)));
    }

    [Fact]
    public async Task CanActOn_EqualPriority_IsFalse()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        EffectivePermissionSet admin = await h.RoleSetAsync(SystemRoleCatalog.AdminSlug).ConfigureAwait(true);

        Assert.False(RoleAuthorizationPolicy.CanActOnMemberPermissions(admin, admin));
    }

    [Fact]
    public async Task CanActOn_LowerPriorityActorOverAdmin_IsFalse()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);

        Assert.False(RoleAuthorizationPolicy.CanActOnMemberPermissions(
            await h.RoleSetAsync(SystemRoleCatalog.MemberSlug).ConfigureAwait(true),
            await h.RoleSetAsync(SystemRoleCatalog.AdminSlug).ConfigureAwait(true)));
    }

    [Fact]
    public async Task CanActOn_HigherPriorityButTargetHoldsPermissionCallerLacks_IsFalse()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await h.UpsertRoleAsync("revoker", 150, [Permissions.OrganizationSessionRevokeAny]).ConfigureAwait(true);
        await h.UpsertRoleAsync("auditor", 10, [Permissions.ComplianceOverseeRead]).ConfigureAwait(true);

        Assert.False(RoleAuthorizationPolicy.CanActOnMemberPermissions(
            await h.RoleSetAsync("revoker").ConfigureAwait(true),
            await h.RoleSetAsync("auditor").ConfigureAwait(true)));
    }

    // ---- guard ----

    [Fact]
    public async Task RequireAuthorityOver_ResolvesTargetOnceAndMapsToStatus()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        MemberId member = await h.AddMemberAsync("member@target.vn", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberId admin = await h.AddMemberAsync("admin@target.vn", SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        MemberRecord memberRecord = (await h.Store.GetMemberAsync(h.Owner.OrganizationId, member).ConfigureAwait(true))!;
        MemberRecord adminRecord = (await h.Store.GetMemberAsync(h.Owner.OrganizationId, admin).ConfigureAwait(true))!;
        RequestContext adminContext = await h.ContextForAsync(admin, SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        CountingResolver resolver = new(h.Resolver);

        OpStatus ok = await MemberTargetAuthorityGuard.RequireAuthorityOverAsync(resolver, h.Owner.Permissions, memberRecord).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, ok);
        Assert.Equal(1, resolver.Calls);

        OpStatus forbidden = await MemberTargetAuthorityGuard.RequireAuthorityOverAsync(resolver, adminContext.Permissions, adminRecord).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, forbidden);
        Assert.Equal(2, resolver.Calls);
    }

    // ---- caller parity ----

    [Fact]
    public async Task SetDisabled_TargetInOtherOrganization_ReturnsNotFound_AndWritesNoAudit()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        (_, MemberId otherOwner) = await h.BootstrapOtherOrganizationAsync().ConfigureAwait(true);

        OpStatus status = await h.Admin.SetDisabledAsync(h.Owner, otherOwner, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Empty(await h.AuditsAsync(AuditAction.MemberDisabled).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetMemberRoles_TargetInOtherOrganization_ReturnsNotFound()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        (_, MemberId otherOwner) = await h.BootstrapOtherOrganizationAsync().ConfigureAwait(true);

        OpStatus status = await h.Rbac.SetMemberRolesAsync(h.Owner, otherOwner, [SystemRoleCatalog.MemberSlug]).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Empty(await h.AuditsAsync(AuditAction.MemberRolesUpdated).ConfigureAwait(true));
    }

    [Fact]
    public async Task RevokeDeviceSession_SessionOfOtherOrganizationMember_ReturnsNotFound_AndRevokesNothing()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        (OrganizationId otherOrganization, MemberId otherOwner) = await h.BootstrapOtherOrganizationAsync().ConfigureAwait(true);
        DeviceSessionId session = await h.AddSessionAsync(otherOrganization, otherOwner).ConfigureAwait(true);

        OpStatus status = await h.Sessions.RevokeDeviceSessionAsync(h.Owner, otherOwner, session).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Null((await h.Store.GetDeviceSessionAsync(otherOrganization, session).ConfigureAwait(true))!.RevokedAt);
        Assert.Empty(await h.AuditsAsync(AuditAction.SessionRevoked).ConfigureAwait(true));
        Assert.Empty(h.Realtime.Disconnected);
    }

    [Fact]
    public async Task SetDisabled_EqualPriorityTarget_ReturnsForbidden()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        (RequestContext admin, MemberId otherAdmin) = await h.TwoAdminsAsync().ConfigureAwait(true);

        OpStatus status = await h.Admin.SetDisabledAsync(admin, otherAdmin, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Empty(await h.AuditsAsync(AuditAction.MemberDisabled).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetMemberRoles_EqualPriorityTarget_ReturnsForbidden()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        (RequestContext admin, MemberId otherAdmin) = await h.TwoAdminsAsync().ConfigureAwait(true);

        OpStatus status = await h.Rbac.SetMemberRolesAsync(admin, otherAdmin, [SystemRoleCatalog.MemberSlug]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Empty(await h.AuditsAsync(AuditAction.MemberRolesUpdated).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetMemberRoles_LowerPriorityTargetHoldsPermissionCallerLacks_ReturnsForbidden()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        MemberId admin = await h.AddMemberAsync("admin@target.vn", SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        MemberId auditor = await h.AddMemberAsync("auditor@target.vn", SystemRoleCatalog.AuditorSlug).ConfigureAwait(true);
        MemberId member = await h.AddMemberAsync("member@target.vn", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        RequestContext adminContext = await h.ContextForAsync(admin, SystemRoleCatalog.AdminSlug).ConfigureAwait(true);

        OpStatus plainMember = await h.Rbac.SetMemberRolesAsync(adminContext, member, [SystemRoleCatalog.MemberSlug]).ConfigureAwait(true);
        OpStatus status = await h.Rbac.SetMemberRolesAsync(adminContext, auditor, [SystemRoleCatalog.MemberSlug]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, plainMember);
        Assert.Equal(OpStatus.Forbidden, status);
        _ = Assert.Single(await h.AuditsAsync(AuditAction.MemberRolesUpdated).ConfigureAwait(true));
    }

    [Fact]
    public async Task RevokeDeviceSession_EqualPriorityOwner_ReturnsForbidden_AndRevokesNothing()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        (RequestContext admin, MemberId otherAdmin) = await h.TwoAdminsAsync().ConfigureAwait(true);
        DeviceSessionId session = await h.AddSessionAsync(h.Owner.OrganizationId, otherAdmin).ConfigureAwait(true);

        OpStatus status = await h.Sessions.RevokeDeviceSessionAsync(admin, otherAdmin, session).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Null((await h.Store.GetDeviceSessionAsync(h.Owner.OrganizationId, session).ConfigureAwait(true))!.RevokedAt);
        Assert.Empty(await h.AuditsAsync(AuditAction.SessionRevoked).ConfigureAwait(true));
        Assert.Empty(h.Realtime.Disconnected);
    }

    [Fact]
    public async Task SetDisabled_LowerPriorityActor_ReturnsForbidden()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        MemberId admin = await h.AddMemberAsync("admin@target.vn", SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        RequestContext adminContext = await h.ContextForAsync(admin, SystemRoleCatalog.AdminSlug).ConfigureAwait(true);

        OpStatus status = await h.Admin.SetDisabledAsync(adminContext, h.Owner.MemberId, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
    }

    [Fact]
    public async Task SetDisabled_SoleOwnerTarget_ByAdmin_ReturnsForbidden_NotConflict()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        MemberId admin = await h.AddMemberAsync("admin@target.vn", SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        RequestContext adminContext = await h.ContextForAsync(admin, SystemRoleCatalog.AdminSlug).ConfigureAwait(true);

        OpStatus status = await h.Admin.SetDisabledAsync(adminContext, h.Owner.MemberId, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.NotEqual(OpStatus.Conflict, status);
    }

    private sealed class CountingResolver : IMemberPermissionResolver
    {
        private readonly IMemberPermissionResolver _inner;

        public CountingResolver(IMemberPermissionResolver inner) => this._inner = inner;

        public int Calls { get; private set; }

        public Task<EffectivePermissionSet> ResolveEffectivePermissionsAsync(MemberRecord member, CancellationToken ct = default)
        {
            this.Calls++;
            return this._inner.ResolveEffectivePermissionsAsync(member, ct);
        }

        public Task<EffectivePermissionSet> RefreshMemberPermissionsAsync(OrganizationId organizationId, MemberId memberId, bool forceEmptyWhenNoAssignments, CancellationToken ct = default)
            => this._inner.RefreshMemberPermissionsAsync(organizationId, memberId, forceEmptyWhenNoAssignments, ct);

        public Task<IReadOnlyList<EffectivePermissionSet>> RefreshMembersPermissionsAsync(OrganizationId organizationId, IReadOnlyList<MemberId> memberIds, CancellationToken ct = default)
            => this._inner.RefreshMembersPermissionsAsync(organizationId, memberIds, ct);

        public ValueTask<EffectivePermissionSet?> RefreshPermissionsIfExpiredAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet currentPermissions, CancellationToken ct = default)
            => this._inner.RefreshPermissionsIfExpiredAsync(organizationId, memberId, currentPermissions, ct);
    }

    private sealed class Harness
    {
        private readonly FakeTimeProvider _time;

        private Harness(InMemoryIdentityStore store, MemberPermissionResolver resolver, RecordingRealtimeControl realtime, FakeTimeProvider time)
        {
            this.Store = store;
            this.Resolver = resolver;
            this.Realtime = realtime;
            this._time = time;
            this.Admin = new MemberAdminService(store, store, store, resolver, realtime, time, new InMemoryPushDeviceRegistry(), new InMemoryDataSubjectStore(), store);
            this.Rbac = new OrganizationRbacService(store, store, resolver, realtime, time);
            this.Sessions = new IdentitySessionService(
                store,
                store,
                store,
                new ConnectionAuthThrottle(),
                resolver,
                realtime,
                time,
                NullLogger<IdentitySessionService>.Instance, new InMemoryPushDeviceRegistry(), store);
            this.Owner = default;
        }

        public InMemoryIdentityStore Store { get; }

        public MemberPermissionResolver Resolver { get; }

        public RecordingRealtimeControl Realtime { get; }

        public MemberAdminService Admin { get; }

        public OrganizationRbacService Rbac { get; }

        public IdentitySessionService Sessions { get; }

        public RequestContext Owner { get; private set; }

        public static async Task<Harness> CreateAsync()
        {
            TestPbkdf2Config.EnsureFastIterations();
            FakeTimeProvider time = new(s_now);
            InMemoryIdentityStore store = new();
            RecordingRealtimeControl realtime = new();
            MemberPermissionResolver resolver = new(store, store, store, realtime, time);
            Harness h = new(store, resolver, realtime, time);
            (OrganizationId organizationId, MemberId ownerId) = await h.BootstrapAsync("primary").ConfigureAwait(false);
            h.Owner = await h.ContextForAsync(organizationId, ownerId, SystemRoleCatalog.OwnerSlug).ConfigureAwait(false);
            return h;
        }

        public Task<(OrganizationId OrganizationId, MemberId OwnerId)> BootstrapOtherOrganizationAsync()
            => this.BootstrapAsync("other");

        public async Task<EffectivePermissionSet> RoleSetAsync(string roleSlug)
        {
            RequestContext context = await this.ContextForAsync(this.Owner.OrganizationId, default, roleSlug).ConfigureAwait(false);
            return context.Permissions;
        }

        public async Task<(RequestContext Admin, MemberId OtherAdmin)> TwoAdminsAsync()
        {
            MemberId first = await this.AddMemberAsync("admin1@target.vn", SystemRoleCatalog.AdminSlug).ConfigureAwait(false);
            MemberId second = await this.AddMemberAsync("admin2@target.vn", SystemRoleCatalog.AdminSlug).ConfigureAwait(false);
            return (await this.ContextForAsync(first, SystemRoleCatalog.AdminSlug).ConfigureAwait(false), second);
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

        public async Task<DeviceSessionId> AddSessionAsync(OrganizationId organizationId, MemberId memberId)
        {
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
            => this.Store.ListAuditLogAsync(this.Owner.OrganizationId, new AuditLogQuery { Action = action, Limit = 50 });

        private Task<(OrganizationId OrganizationId, MemberId OwnerId)> BootstrapAsync(string slug)
            => new ServerBootstrapService(this.Store, this.Store, this.Store, this.Store, this._time).BootstrapAsync(
                new BootstrapOrganizationCommand
                {
                    OrganizationSlug = $"{slug}-target-organization",
                    OrganizationName = $"{slug} Target Organization",
                    OwnerEmail = $"owner@{slug}.vn",
                    OwnerDisplayName = "Owner",
                    OwnerPassword = "Owner-Password-123!",
                });
    }

    private sealed class RecordingRealtimeControl : ISessionRealtimeControl
    {
        public List<(OrganizationId Organization, MemberId Member, DeviceSessionId Session, SessionRevokeReason Reason)> Disconnected { get; } = [];

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
        {
            this.Disconnected.Add((organizationId, memberId, sessionId, reason));
            return Task.CompletedTask;
        }

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
