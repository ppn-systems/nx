// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Rooms;

/// <summary>
/// Administration of the organization's channels by a holder of <c>chat.room.administer</c>. It never returns a
/// message, a topic or anything else said in a room.
/// </summary>
public interface IRoomAdministrationService
{
    /// <summary>A keyset page of public and private channels.</summary>
    Task<(OpStatus Status, IReadOnlyList<AdministeredRoomRecord> Rooms, bool HasMore)> ListRoomsAsync(
        RequestContext context,
        string query,
        AdministeredRoomKindFilter kind,
        AdministeredRoomFilter filter,
        RoomId afterRoomId,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// A keyset page of one channel's members whose name matches <paramref name="query"/>, owners first, then
    /// moderators, then by folded name. <paramref name="afterMemberId"/> and <paramref name="afterRole"/> are the last
    /// row of the page before.
    /// </summary>
    Task<(OpStatus Status, IReadOnlyList<RoomMemberSummaryRecord> Members, bool HasMore)> ListMembersAsync(
        RequestContext context,
        RoomId roomId,
        string query,
        MemberId afterMemberId,
        RoomMemberRole afterRole,
        int limit,
        CancellationToken ct = default);

    /// <summary>Appoints a member as owner or makes them a plain member.</summary>
    Task<OpStatus> SetRoleAsync(
        RequestContext context,
        RoomId roomId,
        MemberId memberId,
        RoomMemberRole role,
        CancellationToken ct = default);

    /// <summary>Adds organization members, never the caller.</summary>
    Task<OpStatus> AddMembersAsync(
        RequestContext context,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default);

    /// <summary>Removes a member.</summary>
    Task<OpStatus> RemoveMemberAsync(RequestContext context, RoomId roomId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Closes or reopens a channel.</summary>
    Task<OpStatus> SetClosedAsync(RequestContext context, RoomId roomId, bool isClosed, CancellationToken ct = default);
}
