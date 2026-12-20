// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Persistence port of friend lookups and friend requests. It holds ids, statuses and counts only; a phone number,
/// a display name and a greeting are never stored. Every method is scoped by organization.
/// </summary>
public interface IChannelFriendRequestStore
{
    /// <summary>
    /// Atomically checks the per-contact cooldown and the per-account daily cap and, when both allow it, inserts
    /// <paramref name="row"/> (a <see cref="ChannelFriendRequestStatus.Pending"/> row).
    /// </summary>
    Task<ChannelFriendReservation> TryReserveAsync(ChannelFriendRequestRecord row, int dailyCap, DateTimeOffset nowUtc, CancellationToken ct = default);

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
