// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Push;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;
using Nx.Domain.Push;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions;

/// <summary>Pins the order of the revoke sequence, the missing push registry, and the stop rule of <see cref="SessionRevoker"/>.</summary>
public sealed class SessionRevokerTests
{
    private static readonly OrganizationId s_organizationId = OrganizationId.NewVersion7();
    private static readonly MemberId s_memberId = MemberId.NewVersion7();
    private static readonly DeviceSessionId s_sessionId = DeviceSessionId.NewVersion7();
    private static readonly DateTimeOffset s_now = new(2026, 12, 22, 8, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RevokeSession_Revoked_RevokesThenInvalidatesPushThenDisconnects(bool stopWhenNothingRevoked)
    {
        List<string> calls = [];
        SessionRevoker revoker = new(new Store(calls, revokes: true), new Realtime(calls), new Push(calls));

        bool revoked = await RevokeOneAsync(revoker, stopWhenNothingRevoked);

        Assert.True(revoked);
        Assert.Equal(["revoke-session", "push-session", "disconnect-session"], calls);
    }

    [Fact]
    public async Task RevokeSession_NothingRevoked_WithStopRule_TouchesNothingElse()
    {
        List<string> calls = [];
        SessionRevoker revoker = new(new Store(calls, revokes: false), new Realtime(calls), new Push(calls));

        bool revoked = await RevokeOneAsync(revoker, stopWhenNothingRevoked: true);

        Assert.False(revoked);
        Assert.Equal(["revoke-session"], calls);
    }

    [Fact]
    public async Task RevokeSession_NothingRevoked_WithoutStopRule_StillInvalidatesAndDisconnects()
    {
        List<string> calls = [];
        SessionRevoker revoker = new(new Store(calls, revokes: false), new Realtime(calls), new Push(calls));

        bool revoked = await RevokeOneAsync(revoker, stopWhenNothingRevoked: false);

        Assert.False(revoked);
        Assert.Equal(["revoke-session", "push-session", "disconnect-session"], calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RevokeAllSessions_RevokesThenInvalidatesPushThenDisconnects_WhateverWasRevoked(bool revokes)
    {
        List<string> calls = [];
        SessionRevoker revoker = new(new Store(calls, revokes), new Realtime(calls), new Push(calls));

        await RevokeAllAsync(revoker);

        Assert.Equal(["revoke-member", "push-member", "disconnect-member"], calls);
    }

    private static Task<bool> RevokeOneAsync(SessionRevoker revoker, bool stopWhenNothingRevoked)
        => revoker.RevokeSessionAsync(
            s_organizationId,
            s_memberId,
            s_sessionId,
            s_memberId,
            SessionRevokeReason.UserSignOut,
            s_now,
            Audit(),
            stopWhenNothingRevoked);

    private static Task RevokeAllAsync(SessionRevoker revoker)
        => revoker.RevokeAllSessionsAsync(s_organizationId, s_memberId, SessionRevokeReason.UserSignOut, s_now, Audit());

    private static AuditLogEntry Audit()
        => AuditLogEntry.Create(s_organizationId, s_memberId, AuditAction.SessionRevoked, s_now, targetMemberId: s_memberId);

    private sealed class Store(List<string> calls, bool revokes) : IDeviceSessionStore
    {
        public Task<bool> RevokeDeviceSessionAsync(OrganizationId organizationId, DeviceSessionId sessionId, MemberId? requiredOwnerMemberId, SessionRevokeReason reason, DateTimeOffset nowUtc, AuditLogEntry auditEntry, CancellationToken ct = default)
        {
            Assert.Equal(s_organizationId, organizationId);
            calls.Add("revoke-session");
            return Task.FromResult(revokes);
        }

        public Task<IReadOnlyList<DeviceSessionId>> RenewOpenSessionsAsync(OrganizationId organizationId, IReadOnlyList<DeviceSessionId> sessionIds, DateTimeOffset nowUtc, DateTimeOffset newIdleExpiresAt, DateTimeOffset renewIfExpiringBefore, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<DeviceSessionId>> RevokeAllMemberSessionsAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, DateTimeOffset nowUtc, AuditLogEntry auditEntry, CancellationToken ct = default)
        {
            Assert.Equal(s_organizationId, organizationId);
            calls.Add("revoke-member");
            return Task.FromResult<IReadOnlyList<DeviceSessionId>>(revokes ? [s_sessionId] : []);
        }

        public Task<DeviceSessionTokenMatch?> ResolveSessionByTokenHashAsync(byte[] tokenHash, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<DeviceSessionRecord?> GetDeviceSessionAsync(OrganizationId organizationId, DeviceSessionId sessionId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<PasswordSignInWrite?> CompletePasswordSignInAsync(OrganizationId organizationId, MemberRecord verifiedMember, DeviceSessionRecord newSession, AuditLogEntry auditEntry, IReadOnlyList<DeviceSessionId> openSessions, Func<DeviceSessionId, AuditLogEntry> endedAudit, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<DeviceSessionRecord?> RotateDeviceSessionTokenAsync(OrganizationId organizationId, DeviceSessionId sessionId, byte[] expectedCurrentTokenHash, byte[] newTokenHash, DateTimeOffset prevValidUntil, DateTimeOffset nowUtc, DateTimeOffset newIdleExpiresAt, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> TouchDeviceSessionForReissueAsync(OrganizationId organizationId, DeviceSessionId sessionId, byte[] currentTokenHash, DateTimeOffset nowUtc, DateTimeOffset newIdleExpiresAt, AuditLogEntry auditEntry, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task TouchDeviceSessionAsync(OrganizationId organizationId, DeviceSessionId sessionId, DateTimeOffset nowUtc, DateTimeOffset newIdleExpiresAt, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<DeviceSessionRecord>> ListActiveDeviceSessionsAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, int limit, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<DeviceSessionId>?> ChangeOwnPasswordAsync(OrganizationId organizationId, MemberRecord verifiedMember, string newPasswordHash, DeviceSessionId? keptSessionId, SessionRevokeReason reason, DateTimeOffset nowUtc, AuditLogEntry auditEntry, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class Realtime(List<string> calls) : ISessionRealtimeControl
    {
        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
        {
            Assert.Equal((s_organizationId, s_memberId, s_sessionId), (organizationId, memberId, sessionId));
            calls.Add("disconnect-session");
            return Task.CompletedTask;
        }

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
        {
            Assert.Equal((s_organizationId, s_memberId), (organizationId, memberId));
            calls.Add("disconnect-member");
            return Task.CompletedTask;
        }

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class Push(List<string> calls) : IPushDeviceRegistry
    {
        public Task<int> InvalidateDevicesForSessionAsync(OrganizationId organizationId, Guid deviceSessionId, CancellationToken ct = default)
        {
            Assert.Equal((s_organizationId, s_sessionId.Value), (organizationId, deviceSessionId));
            calls.Add("push-session");
            return Task.FromResult(1);
        }

        public Task<int> InvalidateDevicesForMemberAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        {
            Assert.Equal((s_organizationId, s_memberId), (organizationId, memberId));
            calls.Add("push-member");
            return Task.FromResult(1);
        }

        public Task<PushDeviceRecord> UpsertDeviceAsync(PushDeviceRecord device, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<int> InvalidateDevicesForSessionsAsync(OrganizationId organizationId, IReadOnlyCollection<DeviceSessionId> deviceSessionIds, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> InvalidateOwnedDeviceAsync(OrganizationId organizationId, MemberId memberId, Guid deviceId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<int> TrimActiveDevicesAsync(OrganizationId organizationId, MemberId memberId, int maxActive, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
