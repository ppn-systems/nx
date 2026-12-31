// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Friends;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Persistence port of friend lookups and friend requests. It holds ids, statuses and counts only; a phone number,
/// a display name and a greeting are never stored. Every method is scoped by organization.
/// </summary>
public interface IChannelFriendRequestStore
{
    /// <summary>
    /// Atomically checks the per-contact cooldown and the per-account daily cap and, when both allow it, inserts
    /// <paramref name="row"/> (a <see cref="ChannelFriendRequestStatus.Pending"/> row). Never called with <see cref="ChannelFriendRequestKind.Undo"/>.
    /// <paramref name="audit"/> is appended in the same transaction: the row and its audit entry exist together or not at all.
    /// </summary>
    Task<ChannelFriendReservation> TryReserveAsync(ChannelFriendRequestRecord row, AuditLogEntry audit, int dailyCap, DateTimeOffset nowUtc, CancellationToken ct = default);

    /// <summary>
    /// Atomically verifies that <paramref name="undoRow"/> targets a sent request of its channel account with no undo in flight and inserts
    /// the pending undo row. It never touches the daily cap or the cooldown, so a withdrawal refunds nothing.
    /// <paramref name="audit"/> is appended in the same transaction: the row and its audit entry exist together or not at all.
    /// </summary>
    Task<ChannelFriendReservation> TryReserveUndoAsync(ChannelFriendRequestRecord undoRow, AuditLogEntry audit, DateTimeOffset nowUtc, CancellationToken ct = default);

    /// <summary>
    /// Marks the undo row and its related send row <see cref="ChannelFriendRequestStatus.Withdrawn"/> in one statement. An undo row
    /// that the Host sweep already expired while the provider call was in flight (<see cref="ChannelFriendRequestStatus.Failed"/> with
    /// error code <c>expired</c>) still withdraws the send row and keeps its own status. Returns <see langword="false"/> when the undo
    /// row is absent in that organization, is neither pending nor expired, or the send row is no longer <see cref="ChannelFriendRequestStatus.Sent"/>.
    /// </summary>
    Task<bool> CompleteUndoAsync(OrganizationId organizationId, Guid undoRequestId, DateTimeOffset nowUtc, CancellationToken ct = default);

    /// <summary>Reads a row, or <see langword="null"/> when it is absent in that organization.</summary>
    Task<ChannelFriendRequestRecord?> GetAsync(OrganizationId organizationId, Guid id, CancellationToken ct = default);

    /// <summary>Counts the blocked rows of one channel account created after <paramref name="sinceUtc"/>.</summary>
    Task<ChannelFriendBlockStreak> GetBlockStreakAsync(OrganizationId organizationId, Guid channelAccountId, DateTimeOffset sinceUtc, CancellationToken ct = default);

    /// <summary>
    /// Host-side expiry that does not depend on the connector. For one channel account (or, when <paramref name="channelAccountId"/> is <see langword="null"/>, every channel account of the organization, as the periodic Host sweep does) it moves every still pending row older than
    /// <paramref name="commandLifetime"/> plus <paramref name="grace"/> to <see cref="ChannelFriendRequestStatus.Failed"/> with error code
    /// <c>expired</c>, and in the same transaction expires its unfinished connector command and overwrites that command's request payload
    /// (which carries the phone number). The expired row still counts against the daily cap and the cooldown, fail-closed, because the
    /// command may have reached the provider. Returns the number of rows expired.
    /// </summary>
    Task<int> ExpireStaleAsync(OrganizationId organizationId, Guid? channelAccountId, DateTimeOffset nowUtc, TimeSpan commandLifetime, TimeSpan grace, CancellationToken ct = default);

    /// <summary>
    /// Moves a still pending row to a final status. Returns <see langword="false"/> when the row is absent in that
    /// organization or is no longer pending.
    /// </summary>
    Task<bool> SetOutcomeAsync(
        OrganizationId organizationId,
        Guid id,
        ChannelFriendRequestStatus status,
        string? providerUserId,
        string? errorCode,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
