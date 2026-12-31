// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.DataSubjects;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.Roles;

/// <summary>An organization keeps an active owner without an expiry, and an erasure needs the authority a disable needs.</summary>
public sealed class OwnerPermanenceTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Erasure_OfATargetWithAPermissionTheCallerLacks_IsForbidden_LikeADisable()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId admin = await f.AddMemberAsync("admin", SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        MemberId auditor = await f.AddMemberAsync("auditor", SystemRoleCatalog.AuditorSlug).ConfigureAwait(true);
        RequestContext adminContext = await f.ContextAsync(admin, SystemRoleCatalog.AdminSlug).ConfigureAwait(true);

        OpStatus disable = await f.Admin.SetDisabledAsync(adminContext, auditor, true).ConfigureAwait(true);
        (OpStatus erase, Guid id) = await f.Subjects.CreateAsync(adminContext, DataSubjectRequestKind.MemberErasure, auditor.Value, Guid.Empty, "auditor@op.vn").ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, disable);
        Assert.Equal(OpStatus.Forbidden, erase);
        Assert.Equal(Guid.Empty, id);
        Assert.Empty(f.Data.Requests);
        Assert.Empty(f.Data.Audits);
    }

    [Fact]
    public async Task Erasure_OfTheOnlyPermanentOwner_IsConflict_WhenTheOtherOwnerExpires()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId expiring = await f.AddMemberAsync("expiring", SystemRoleCatalog.OwnerSlug, s_now.AddDays(30)).ConfigureAwait(true);
        RequestContext context = await f.ContextAsync(expiring, SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);

        (OpStatus status, _) = await f.Subjects.CreateAsync(context, DataSubjectRequestKind.MemberErasure, f.Owner.MemberId.Value, Guid.Empty, "owner@op.vn").ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Empty(f.Data.Requests);
    }

    [Fact]
    public async Task Run_ForAnOwnerWhoBecameTheLastOne_BlocksTheRequest_WithItsAuditRow()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId second = await f.AddMemberAsync("second", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        (OpStatus created, Guid id) = await f.Subjects.CreateAsync(f.Owner, DataSubjectRequestKind.MemberErasure, second.Value, Guid.Empty, "second@op.vn").ConfigureAwait(true);
        RequestContext secondContext = await f.ContextAsync(second, SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        OpStatus disabled = await f.Admin.SetDisabledAsync(secondContext, f.Owner.MemberId, true).ConfigureAwait(true);
        DataSubjectRequest queued = (await f.Data.GetAsync(f.Owner.OrganizationId, id).ConfigureAwait(true))!;

        DataSubjectRequest result = await f.Runner.RunAsync(queued, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, created);
        Assert.Equal(OpStatus.Ok, disabled);
        Assert.Equal(DataSubjectRequestStatus.Blocked, result.Status);
        Assert.Equal(DataSubjectRequestStatus.Blocked, (await f.Data.GetAsync(f.Owner.OrganizationId, id).ConfigureAwait(true))!.Status);
        Assert.False(await f.Data.IsMemberErasedAsync(f.Owner.OrganizationId, second).ConfigureAwait(true));
        AuditLogEntry audit = Assert.Single(f.Data.Audits, static a => a.Action == AuditAction.DataSubjectRequestBlocked);
        Assert.Equal(second, audit.TargetMemberId);
        Assert.Equal(f.Owner.MemberId, audit.ActorMemberId);
        Assert.Equal(id, audit.TargetId);
        Assert.DoesNotContain(f.Data.Audits, static a => a.Action == AuditAction.MemberErased);
    }

    [Fact]
    public async Task SettingAnExpiry_OnTheOnlyPermanentOwner_IsConflict()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        _ = await f.AddMemberAsync("expiring", SystemRoleCatalog.OwnerSlug, s_now.AddDays(30)).ConfigureAwait(true);

        OpStatus status = await f.SetOwnerAsync(f.Owner.MemberId, s_now.AddDays(365)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
    }

    [Fact]
    public async Task SettingAnExpiry_WhileAnotherPermanentOwnerExists_IsAllowed()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId second = await f.AddMemberAsync("second", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);

        OpStatus status = await f.SetOwnerAsync(second, s_now.AddDays(30)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
    }

    [Fact]
    public async Task Disabling_TheLastPermanentOwner_IsConflict_WhenTheOtherOwnerExpires()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId expiring = await f.AddMemberAsync("expiring", SystemRoleCatalog.OwnerSlug, s_now.AddDays(30)).ConfigureAwait(true);
        RequestContext context = await f.ContextAsync(expiring, SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);

        OpStatus status = await f.Admin.SetDisabledAsync(context, f.Owner.MemberId, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
    }

    [Fact]
    public async Task AnOrganizationWhoseOwnersAllExpire_CannotGetWorse_AndCanBeRepaired()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId other = await f.AddMemberAsync("other", SystemRoleCatalog.OwnerSlug, s_now.AddDays(30)).ConfigureAwait(true);
        MemberId plain = await f.AddMemberAsync("plain", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        // The state an earlier version allowed: written past the guard, as it is found in an existing database.
        await f.ForceOwnerExpiryAsync(f.Owner.MemberId, s_now.AddDays(10)).ConfigureAwait(true);

        OpStatus disableOwner = await f.Admin.SetDisabledAsync(f.Owner, other, true).ConfigureAwait(true);
        OpStatus demoteOwner = await f.Rbac.SetMemberRolesAsync(f.Owner, other, [SystemRoleCatalog.MemberSlug]).ConfigureAwait(true);
        OpStatus disablePlain = await f.Admin.SetDisabledAsync(f.Owner, plain, true).ConfigureAwait(true);
        OpStatus repair = await f.SetOwnerAsync(other, null).ConfigureAwait(true);
        OpStatus demoteAfterRepair = await f.Rbac.SetMemberRolesAsync(f.Owner, f.Owner.MemberId, [SystemRoleCatalog.MemberSlug]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, disableOwner);
        Assert.Equal(OpStatus.Conflict, demoteOwner);
        Assert.Equal(OpStatus.Ok, disablePlain);
        Assert.Equal(OpStatus.Ok, repair);
        Assert.Equal(OpStatus.Ok, demoteAfterRepair);
    }

    private sealed class Fixture
    {
        private readonly InMemoryIdentityStore _store;

        private Fixture(InMemoryIdentityStore store, FakeTimeProvider time)
        {
            _store = store;
            this.Data = new InMemoryDataSubjectStore(store);
            SilentRealtime realtime = new();
            MemberPermissionResolver resolver = new(store, store, store, realtime, time);
            this.Admin = new MemberAdminService(store, store, store, resolver, realtime, time, new InMemoryPushDeviceRegistry(), this.Data, store);
            this.Rbac = new OrganizationRbacService(store, store, resolver, realtime, time);
            this.Subjects = new DataSubjectService(this.Data, this.Data, store, resolver, new InMemoryStorageObjectStore(), new InMemoryStoredObjectWriter(), store, time, new DataSubjectSettings());
            this.Runner = new DataSubjectErasureRunner(this.Data, this.Data, this.Data, realtime, time);
        }

        public InMemoryDataSubjectStore Data { get; }

        public MemberAdminService Admin { get; }

        public OrganizationRbacService Rbac { get; }

        public DataSubjectService Subjects { get; }

        public DataSubjectErasureRunner Runner { get; }

        public RequestContext Owner { get; private set; }

        public static async Task<Fixture> CreateAsync()
        {
            TestPbkdf2Config.EnsureFastIterations();
            FakeTimeProvider time = new(s_now);
            InMemoryIdentityStore store = new();
            (OrganizationId organization, MemberId owner) = await new ServerBootstrapService(store, store, store, store, time).BootstrapAsync(
                new BootstrapOrganizationCommand
                {
                    OrganizationSlug = "op-organization",
                    OrganizationName = "Op Organization",
                    OwnerEmail = "owner@op.vn",
                    OwnerDisplayName = "Owner",
                    OwnerPassword = "Owner-Password-123!",
                }).ConfigureAwait(false);

            Fixture fixture = new(store, time);
            fixture.Owner = await fixture.ContextAsync(organization, owner, SystemRoleCatalog.OwnerSlug).ConfigureAwait(false);
            return fixture;
        }

        public Task<RequestContext> ContextAsync(MemberId member, string slug)
            => this.ContextAsync(this.Owner.OrganizationId, member, slug);

        public Task<OpStatus> SetOwnerAsync(MemberId member, DateTimeOffset? expiresAt)
            => this.Rbac.SetMemberRolesAsync(this.Owner, member, [SystemRoleCatalog.OwnerSlug], [expiresAt]);

        public async Task ForceOwnerExpiryAsync(MemberId member, DateTimeOffset expiresAt)
        {
            SetMemberRolesOutcome outcome = await _store.SetMemberRolesAsync(
                this.Owner.OrganizationId,
                member,
                [new MemberRoleAssignment(await this.RoleIdAsync(this.Owner.OrganizationId, SystemRoleCatalog.OwnerSlug).ConfigureAwait(false), expiresAt)],
                true,
                s_now,
                AuditLogEntry.Create(this.Owner.OrganizationId, member, AuditAction.MemberRolesUpdated, s_now, targetMemberId: member), basedOn: null, null).ConfigureAwait(false);
            Assert.Equal(MemberMutationStatus.Applied, outcome.Status);
        }

        public async Task<MemberId> AddMemberAsync(string name, string slug, DateTimeOffset? expiresAt = null)
        {
            OrganizationId organization = this.Owner.OrganizationId;
            MemberId id = MemberId.NewVersion7();
            await _store.CreateProvisionedMemberAsync(
                organization,
                new MemberRecord
                {
                    OrganizationId = organization,
                    Id = id,
                    DisplayName = name,
                    EmailNormalized = name + "@op.vn",
                    Role = OrganizationRole.Member,
                    Status = MemberStatus.Active,
                    PasswordHash = Pbkdf2.Encoded.Hash("Temp-Password-123!"),
                    CreatedAt = s_now,
                },
                [new MemberRoleAssignment(await this.RoleIdAsync(organization, slug).ConfigureAwait(false), expiresAt)],
                AuditLogEntry.Create(organization, this.Owner.MemberId, AuditAction.MemberProvisioned, s_now, targetMemberId: id))
                .ConfigureAwait(false);
            return id;
        }

        private async Task<RoleId> RoleIdAsync(OrganizationId organization, string slug)
            => (await _store.ListOrganizationRolesAsync(organization).ConfigureAwait(false)).Single(r => r.Slug == slug).Id;

        private async Task<RequestContext> ContextAsync(OrganizationId organization, MemberId member, string slug)
        {
            IReadOnlyList<OrganizationRoleDefinition> roles = await _store.ListOrganizationRolesAsync(organization).ConfigureAwait(false);
            return new RequestContext(
                organization,
                member,
                DeviceSessionId.NewVersion7(),
                Guid.NewGuid(),
                OrganizationRole.Member,
                OrganizationCapabilities.None,
                EffectivePermissionSet.FromDefinitions([roles.Single(r => r.Slug == slug)]),
                1,
                1UL,
                CancellationToken.None);
        }
    }

    private sealed class SilentRealtime : ISessionRealtimeControl
    {
        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
