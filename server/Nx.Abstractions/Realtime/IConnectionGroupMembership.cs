// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Realtime;

/// <summary>
/// Segregated realtime port managing connection-to-organization, member, and room group memberships.
/// </summary>
public interface IConnectionGroupMembership
{
    /// <summary>
    /// Starts recording the room group removals of one member, in memory. A caller that joins the member to rooms it read
    /// from, or wrote to, the store opens the watch before that read or write and settles it after the join: a removal
    /// that ran in between cannot undo the join by itself.
    /// </summary>
    IRoomGroupWatch WatchMemberRooms(OrganizationId organizationId, MemberId memberId);

    /// <summary>
    /// Joins an authenticated connection to its organization and member realtime groups.
    /// </summary>
    Task JoinAuthenticatedGroupsAsync(
        ulong connectionKey,
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>
    /// Joins an authenticated connection to its room timeline groups (<c>r:{organizationId:N}:{roomId:N}</c>).
    /// </summary>
    Task JoinRoomGroupsAsync(
        ulong connectionKey,
        OrganizationId organizationId,
        IReadOnlyList<RoomId> roomIds,
        CancellationToken ct = default);

    /// <summary>
    /// Adds all active connections of <paramref name="memberId"/> in <paramref name="organizationId"/> to the room group.
    /// </summary>
    Task AddMemberToRoomGroupAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>
    /// Removes all active connections of <paramref name="memberId"/> in <paramref name="organizationId"/> from the room group.
    /// Call it after the removal committed. It always runs to the end: <paramref name="ct"/> does not cancel it.
    /// </summary>
    Task RemoveMemberFromRoomGroupAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        CancellationToken ct = default);
}

/// <summary>The room group removals of one member since <see cref="IConnectionGroupMembership.WatchMemberRooms"/>.</summary>
public interface IRoomGroupWatch : IDisposable
{
    /// <summary>
    /// Does nothing when no removal was recorded. Otherwise takes the member's connections out of the recorded rooms
    /// first, then calls <paramref name="readMemberRoomIds"/> and joins again those the member still belongs to. A read
    /// that fails or is cancelled leaves them out.
    /// </summary>
    Task SettleAsync(
        Func<CancellationToken, Task<IReadOnlyList<RoomId>>> readMemberRoomIds,
        CancellationToken ct = default);
}
