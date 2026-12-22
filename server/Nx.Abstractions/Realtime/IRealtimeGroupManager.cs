// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Realtime;

/// <summary>
/// Segregated realtime port managing connection-to-organization, member, and room group memberships.
/// </summary>
public interface IRealtimeGroupManager
{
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
    /// </summary>
    Task RemoveMemberFromRoomGroupAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        CancellationToken ct = default);
}
