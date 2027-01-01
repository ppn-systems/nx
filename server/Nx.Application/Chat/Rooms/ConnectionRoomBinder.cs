// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Realtime;
using Nx.Domain.Identifiers;

namespace Nx.Application.Chat.Rooms;

/// <summary>Binds a live connection to the realtime groups of the rooms its member belongs to.</summary>
public sealed class ConnectionRoomBinder : IConnectionRoomBinder
{
    private readonly IRoomStore _roomStore;
    private readonly IConnectionGroupMembership _realtimeGroups;

    /// <summary>Initializes a new <see cref="ConnectionRoomBinder"/>.</summary>
    public ConnectionRoomBinder(
        IRoomStore roomStore,
        IConnectionGroupMembership realtimeGroups)
    {
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(realtimeGroups);

        _roomStore = roomStore;
        _realtimeGroups = realtimeGroups;
    }

    /// <inheritdoc />
    public async Task BindConnectionRoomsAsync(RequestContext context, CancellationToken ct = default)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty || context.ConnectionKey == 0)
        {
            return;
        }

        // Opened before the read: a removal that commits after it is recorded here.
        using IRoomGroupWatch watch = _realtimeGroups.WatchMemberRooms(context.OrganizationId, context.MemberId);
        IReadOnlyList<RoomId> roomIds = await _roomStore
            .ListActiveMemberRoomIdsAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);
        if (roomIds.Count == 0)
        {
            return;
        }

        await _realtimeGroups
            .JoinRoomsAndSettleAsync(watch, _roomStore, context.ConnectionKey, context.OrganizationId, context.MemberId, roomIds, ct)
            .ConfigureAwait(false);
    }
}
