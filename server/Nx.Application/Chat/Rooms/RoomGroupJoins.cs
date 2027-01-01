// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Realtime;
using Nx.Domain.Identifiers;

namespace Nx.Application.Chat.Rooms;

/// <summary>
/// Room group joins that cannot outlive a removal. The caller opens the watch before it reads or writes the membership it
/// joins from; the watch is settled after the join, also when the join fails.
/// </summary>
internal static class RoomGroupJoins
{
    public static async Task JoinRoomsAndSettleAsync(
        this IConnectionGroupMembership groups,
        IRoomGroupWatch watch,
        IRoomStore rooms,
        ulong connectionKey,
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<RoomId> roomIds,
        CancellationToken ct)
    {
        try
        {
            await groups.JoinRoomGroupsAsync(connectionKey, organizationId, roomIds, ct).ConfigureAwait(false);
        }
        finally
        {
            await watch.SettleAsync(rooms, organizationId, memberId, ct).ConfigureAwait(false);
        }
    }

    public static async Task AddMemberAndSettleAsync(
        this IConnectionGroupMembership groups,
        IRoomGroupWatch watch,
        IRoomStore rooms,
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        CancellationToken ct)
    {
        try
        {
            await groups.AddMemberToRoomGroupAsync(organizationId, memberId, roomId, ct).ConfigureAwait(false);
        }
        finally
        {
            await watch.SettleAsync(rooms, organizationId, memberId, ct).ConfigureAwait(false);
        }
    }

    private static Task SettleAsync(
        this IRoomGroupWatch watch,
        IRoomStore rooms,
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct)
        => watch.SettleAsync(token => rooms.ListActiveMemberRoomIdsAsync(organizationId, memberId, token), ct);
}
