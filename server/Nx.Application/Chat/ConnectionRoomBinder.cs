// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Chat;

/// <summary>Binds a live connection to the realtime groups of the rooms its member belongs to.</summary>
public sealed class ConnectionRoomBinder : IConnectionRoomBinder
{
    private readonly IRoomStore _roomStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IRealtimeGroupManager _realtimeGroups;

    /// <summary>Initializes a new <see cref="ConnectionRoomBinder"/>.</summary>
    public ConnectionRoomBinder(
        IRoomStore roomStore,
        IMemberDirectoryReader memberDirectory,
        IRealtimeGroupManager realtimeGroups)
    {
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(realtimeGroups);

        _roomStore = roomStore;
        _memberDirectory = memberDirectory;
        _realtimeGroups = realtimeGroups;
    }

    /// <inheritdoc />
    public async Task BindConnectionRoomsAsync(RequestContext context, CancellationToken ct = default)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty || context.ConnectionKey == 0)
        {
            return;
        }

        MemberRecord? caller = await _memberDirectory
            .GetMemberAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);
        if (caller is null || caller.Status != MemberStatus.Active)
        {
            return;
        }

        IReadOnlyList<RoomId> roomIds = await _roomStore
            .ListMemberRoomIdsAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);

        await _realtimeGroups
            .JoinRoomGroupsAsync(context.ConnectionKey, context.OrganizationId, roomIds, ct)
            .ConfigureAwait(false);
    }
}
