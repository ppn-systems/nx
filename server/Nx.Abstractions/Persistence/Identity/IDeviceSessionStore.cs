// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Sessions;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>What a password sign-in wrote: the new session, and the sessions the device limit ended for it.</summary>
public sealed record PasswordSignInWrite(DeviceSessionRecord Session, IReadOnlyList<DeviceSessionId> EndedSessions);

/// <summary>
/// Segregated persistence port for device session authentication, token rotation, and revocation.
/// </summary>
public interface IDeviceSessionStore
{
    /// <summary>Resolves the owning organization and device session identifier for a presented token hash.</summary>
    Task<DeviceSessionTokenMatch?> ResolveSessionByTokenHashAsync(byte[] tokenHash, CancellationToken ct = default);

    /// <summary>Gets a device session strictly inside <paramref name="organizationId"/>.</summary>
    Task<DeviceSessionRecord?> GetDeviceSessionAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        CancellationToken ct = default);

    /// <summary>
    /// Activates an invited member if needed, creates/replaces a device session, and records an audit entry, in one
    /// transaction that holds the member. Writes nothing and returns <see langword="null"/> when the member's status or
    /// password hash is no longer the one in <paramref name="verifiedMember"/>. The stored end times are never later
    /// than the organization's sign-in rules allow. In the same transaction, when the rules limit the devices of a
    /// member, ends the sessions over the limit: never the new one, and first those unused for longest, where the
    /// sessions in <paramref name="openSessions"/> count as in use. <paramref name="endedAudit"/> gives the audit row
    /// of each ended session.
    /// </summary>
    Task<PasswordSignInWrite?> CompletePasswordSignInAsync(
        OrganizationId organizationId,
        MemberRecord verifiedMember,
        DeviceSessionRecord newSession,
        AuditLogEntry auditEntry,
        IReadOnlyList<DeviceSessionId> openSessions,
        Func<DeviceSessionId, AuditLogEntry> endedAudit,
        CancellationToken ct = default);

    /// <summary>
    /// Atomically rotates the active token hash while retaining the previous hash for the overlap window
    /// and shifting up to three retired hashes for reuse/theft detection.
    /// </summary>
    Task<DeviceSessionRecord?> RotateDeviceSessionTokenAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        byte[] expectedCurrentTokenHash,
        byte[] newTokenHash,
        DateTimeOffset prevValidUntil,
        DateTimeOffset nowUtc,
        DateTimeOffset newIdleExpiresAt,
        CancellationToken ct = default);

    /// <summary>
    /// Like <see cref="TouchDeviceSessionAsync"/>, for an overlap resume that gives the current token out again: writes
    /// <paramref name="auditEntry"/> in the same transaction. Returns <see langword="false"/>, and writes nothing, when
    /// the session is revoked or its current token hash is no longer <paramref name="currentTokenHash"/>.
    /// </summary>
    Task<bool> TouchDeviceSessionForReissueAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        byte[] currentTokenHash,
        DateTimeOffset nowUtc,
        DateTimeOffset newIdleExpiresAt,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>Updates last-seen and idle expiration timestamps when authenticating with an overlap token.</summary>
    Task TouchDeviceSessionAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        DateTimeOffset nowUtc,
        DateTimeOffset newIdleExpiresAt,
        CancellationToken ct = default);

    /// <summary>
    /// In one statement, returns which of <paramref name="sessionIds"/> are live at <paramref name="nowUtc"/> (not revoked,
    /// not past idle or absolute expiry) and moves the idle expiry of the live ones that would end before
    /// <paramref name="renewIfExpiringBefore"/> to <paramref name="newIdleExpiresAt"/>. Both times are clamped to the
    /// absolute expiry of each session. A session whose idle expiry has reached the absolute expiry has its last-seen time
    /// written instead, once it is older than <paramref name="newIdleExpiresAt"/> minus
    /// <paramref name="renewIfExpiringBefore"/>.
    /// </summary>
    Task<IReadOnlyList<DeviceSessionId>> RenewOpenSessionsAsync(
        OrganizationId organizationId,
        IReadOnlyList<DeviceSessionId> sessionIds,
        DateTimeOffset nowUtc,
        DateTimeOffset newIdleExpiresAt,
        DateTimeOffset renewIfExpiringBefore,
        CancellationToken ct = default);

    /// <summary>Revokes a single device session strictly inside <paramref name="organizationId"/> and records an audit entry.</summary>
    Task<bool> RevokeDeviceSessionAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        MemberId? requiredOwnerMemberId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>
    /// Lists a member's sessions that are not revoked and not past idle/absolute expiry at <paramref name="nowUtc"/>,
    /// newest <c>last_seen_at</c> first, at most <paramref name="limit"/> rows.
    /// </summary>
    Task<IReadOnlyList<DeviceSessionRecord>> ListActiveDeviceSessionsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DateTimeOffset nowUtc,
        int limit,
        CancellationToken ct = default);

    /// <summary>Revokes all active device sessions for <paramref name="memberId"/> inside <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<DeviceSessionId>> RevokeAllMemberSessionsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>
    /// Stores the member's own new password and clears <c>must_change_password</c>, only while the member is still active
    /// and still has the password hash carried by <paramref name="verifiedMember"/>. In the same transaction, when
    /// <paramref name="keptSessionId"/> is given, revokes every other device session of the member.
    /// </summary>
    /// <returns>The revoked sessions, or <see langword="null"/> when the write was refused and nothing changed.</returns>
    Task<IReadOnlyList<DeviceSessionId>?> ChangeOwnPasswordAsync(
        OrganizationId organizationId,
        MemberRecord verifiedMember,
        string newPasswordHash,
        DeviceSessionId? keptSessionId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);
}
