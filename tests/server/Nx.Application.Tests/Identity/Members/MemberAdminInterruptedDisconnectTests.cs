// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Push;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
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

namespace Nx.Application.Tests.Identity.Members;

/// <summary>A committed disable or password reset disconnects the member, or can be repeated until it has.</summary>
public sealed class MemberAdminInterruptedDisconnectTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    private const string NewPassword = "Brand-New-Password-9!";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PushRegistryThrows_TheMemberIsStillDisconnected(bool disable)
    {
        IPushDeviceRegistry push = Substitute.For<IPushDeviceRegistry>();
        _ = push.InvalidateDevicesForMemberAsync(default, default, default)
            .ThrowsAsyncForAnyArgs(new InvalidOperationException("push registry down"));
        Fixture f = await Fixture.CreateAsync(push).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => f.ActAsync(disable)).ConfigureAwait(true);

        Assert.False(f.Realtime.Connected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TokenCancelledAfterTheCommit_TheMemberIsStillDisconnected(bool disable)
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        using CancellationTokenSource caller = new();
        f.Store.AfterCommit = caller.Cancel;

        Assert.Equal(OpStatus.Ok, await f.ActAsync(disable, caller.Token).ConfigureAwait(true));

        Assert.True(caller.IsCancellationRequested);
        Assert.False(f.Realtime.Connected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RepeatedAfterAFailedDisconnect_DisconnectsTheMember(bool disable)
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        f.Realtime.Fail = true;
        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => f.ActAsync(disable)).ConfigureAwait(true);
        Assert.True(f.Realtime.Connected);
        f.Realtime.Fail = false;

        Assert.Equal(OpStatus.Ok, await f.ActAsync(disable).ConfigureAwait(true));

        Assert.False(f.Realtime.Connected);
        if (disable)
        {
            _ = Assert.Single(await f.AuditsAsync(AuditAction.MemberDisabled).ConfigureAwait(true));
        }
    }

    private sealed class Fixture
    {
        private InMemoryIdentityStore _identity = null!;
        private MemberAdminService _service = null!;
        private RequestContext _owner;
        private MemberId _target;

        public CommitHookStore Store { get; private set; } = null!;

        public OneConnection Realtime { get; private set; } = null!;

        public static async Task<Fixture> CreateAsync(IPushDeviceRegistry? push = null)
        {
            TestPbkdf2Config.EnsureFastIterations();
            FakeTimeProvider time = new(s_now);
            InMemoryIdentityStore store = new();
            (OrganizationId organization, MemberId ownerId) = await new ServerBootstrapService(store, store, store, store, time)
                .BootstrapAsync(new BootstrapOrganizationCommand
                {
                    OrganizationSlug = "interrupted-organization",
                    OrganizationName = "Interrupted Organization",
                    OwnerEmail = "owner@interrupted.vn",
                    OwnerDisplayName = "Owner",
                    OwnerPassword = "Owner-Password-123!",
                }).ConfigureAwait(false);
            IReadOnlyList<OrganizationRoleDefinition> roles = await store.ListOrganizationRolesAsync(organization).ConfigureAwait(false);
            MemberId target = MemberId.NewVersion7();
            await store.CreateProvisionedMemberAsync(
                organization,
                new MemberRecord
                {
                    OrganizationId = organization,
                    Id = target,
                    DisplayName = "Target",
                    EmailNormalized = "target@interrupted.vn",
                    Role = OrganizationRole.Member,
                    Status = MemberStatus.Active,
                    PasswordHash = "hash",
                    CreatedAt = s_now,
                },
                [new MemberRoleAssignment(roles.Single(static r => r.Slug == SystemRoleCatalog.MemberSlug).Id, null)],
                AuditLogEntry.Create(organization, ownerId, AuditAction.MemberProvisioned, s_now, targetMemberId: target)).ConfigureAwait(false);
            _ = await store.CompletePasswordSignInAsync(
                organization,
                (await store.GetMemberAsync(organization, target).ConfigureAwait(false))!,
                new DeviceSessionRecord
                {
                    OrganizationId = organization,
                    Id = DeviceSessionId.NewVersion7(),
                    MemberId = target,
                    DeviceId = Guid.NewGuid(),
                    DeviceName = "Phone",
                    TokenHash = new byte[32],
                    CreatedAt = s_now,
                    LastSeenAt = s_now,
                    IdleExpiresAt = s_now.AddDays(30),
                    AbsoluteExpiresAt = s_now.AddDays(90),
                },
                AuditLogEntry.Create(organization, target, AuditAction.PasswordSignInSucceeded, s_now, targetMemberId: target), [], static _ => throw new InvalidOperationException("No device limit is set.")).ConfigureAwait(false);

            CommitHookStore administration = new(store);
            OneConnection realtime = new();
            MemberPermissionResolver resolver = new(store, store, store, realtime, time);
            return new Fixture
            {
                _identity = store,
                _target = target,
                _owner = new RequestContext(
                    organization,
                    ownerId,
                    DeviceSessionId.NewVersion7(),
                    Guid.NewGuid(),
                    OrganizationRole.Owner,
                    OrganizationCapabilities.None,
                    EffectivePermissionSet.FromDefinitions([roles.Single(static r => r.Slug == SystemRoleCatalog.OwnerSlug)]),
                    1,
                    1UL,
                    CancellationToken.None),
                _service = new MemberAdminService(
                    store, administration, store, resolver, realtime, time, push ?? new InMemoryPushDeviceRegistry(), new InMemoryDataSubjectStore(), store),
                Store = administration,
                Realtime = realtime,
            };
        }

        public async Task<OpStatus> ActAsync(bool disable, CancellationToken ct = default)
            => disable
                ? await _service.SetDisabledAsync(_owner, _target, true, ct).ConfigureAwait(false)
                : (await _service.ResetPasswordAsync(_owner, _target, NewPassword, ct).ConfigureAwait(false)).Status;

        public Task<IReadOnlyList<AuditLogListItem>> AuditsAsync(AuditAction action)
            => _identity.ListAuditEntriesAsync(_owner.OrganizationId, new AuditLogQuery { Actions = [action], Limit = 50 });
    }

    private sealed class CommitHookStore(IMemberAdministrationStore inner) : IMemberAdministrationStore
    {
        public Action? AfterCommit { get; set; }

        public async Task<MemberMutationOutcome> DisableMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, DateTimeOffset nowUtc, AuditLogEntry auditEntry, CancellationToken ct = default)
            => this.Committed(await inner.DisableMemberAsync(organizationId, memberId, reason, nowUtc, auditEntry, ct).ConfigureAwait(false));

        public async Task<MemberMutationOutcome> ResetMemberPasswordAsync(OrganizationId organizationId, MemberId memberId, string newPasswordHash, SessionRevokeReason reason, DateTimeOffset nowUtc, AuditLogEntry auditEntry, CancellationToken ct = default)
            => this.Committed(await inner.ResetMemberPasswordAsync(organizationId, memberId, newPasswordHash, reason, nowUtc, auditEntry, ct).ConfigureAwait(false));

        public Task<MemberMutationOutcome> EnableMemberAsync(OrganizationId organizationId, MemberId memberId, AuditLogEntry auditEntry, CancellationToken ct = default)
            => inner.EnableMemberAsync(organizationId, memberId, auditEntry, ct);

        public Task<MemberMutationOutcome> UpdateMemberIdentityAsync(OrganizationId organizationId, MemberId memberId, string? displayName, string? emailNormalized, Func<bool, bool, AuditLogEntry> auditFor, CancellationToken ct = default)
            => inner.UpdateMemberIdentityAsync(organizationId, memberId, displayName, emailNormalized, auditFor, ct);

        private MemberMutationOutcome Committed(MemberMutationOutcome outcome)
        {
            this.AfterCommit?.Invoke();
            return outcome;
        }
    }

    // The member's one open connection. Like a real send, a disconnect gives up when its token is cancelled.
    private sealed class OneConnection : ISessionRealtimeControl
    {
        public bool Connected { get; private set; } = true;

        public bool Fail { get; set; }

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
            => this.Disconnect(ct);

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => this.Disconnect(ct);

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
            => Task.CompletedTask;

        private Task Disconnect(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (this.Fail)
            {
                throw new InvalidOperationException("disconnect interrupted");
            }

            this.Connected = false;
            return Task.CompletedTask;
        }
    }
}
