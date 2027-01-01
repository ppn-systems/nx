// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Administration;

namespace Nx.Socket.Chat.Abstractions;

/// <summary>
/// Administration of the organization's channels (<c>chat.room.administer</c>). It reads and changes rooms and their
/// members, never messages.
/// </summary>
public interface IRoomAdministrationSocketClient
{
    /// <summary>Lists a keyset page of channels; <paramref name="afterRoomId"/> empty asks for the first page.</summary>
    Task<AdministeredRoomsOutcome> ListRoomsAsync(
        string query,
        AdministeredRoomKindFilter kind,
        AdministeredRoomFilter filter,
        Guid afterRoomId,
        int limit = 50,
        CancellationToken ct = default);

    /// <summary>
    /// Lists a page of one channel's members whose name matches <paramref name="query"/>, owners first, then by name;
    /// <paramref name="afterMemberId"/> empty asks for the first page, otherwise it and <paramref name="afterRole"/> are
    /// the last row shown.
    /// </summary>
    Task<AdministeredRoomMembersOutcome> ListMembersAsync(
        Guid roomId,
        string query,
        Guid afterMemberId,
        RoomMemberRole afterRole,
        int limit = 50,
        CancellationToken ct = default);

    /// <summary>
    /// Lists numbered page <paramref name="page"/> (from 1) of the channels in the order of <paramref name="sort"/>, with
    /// the total of every channel that matches.
    /// </summary>
    Task<AdministeredRoomsOutcome> ListRoomsPageAsync(
        string query,
        AdministeredRoomKindFilter kind,
        AdministeredRoomFilter filter,
        int page,
        AdministeredRoomSort sort = default,
        bool descending = false,
        int limit = 50,
        CancellationToken ct = default);

    /// <summary>
    /// Lists numbered page <paramref name="page"/> (from 1) of one channel's members whose name matches
    /// <paramref name="query"/>, owners first, then by name, with their total.
    /// </summary>
    Task<AdministeredRoomMembersOutcome> ListMembersPageAsync(
        Guid roomId,
        string query,
        int page,
        int limit = 50,
        CancellationToken ct = default);

    /// <summary>Appoints a member of the room as owner, or makes an owner a plain member.</summary>
    Task<OpStatus> SetRoleAsync(Guid roomId, Guid memberId, RoomMemberRole role, CancellationToken ct = default);

    /// <summary>Adds members to a channel.</summary>
    Task<OpStatus> AddMembersAsync(Guid roomId, Guid[] memberIds, CancellationToken ct = default);

    /// <summary>Removes a member from a channel.</summary>
    Task<OpStatus> RemoveMemberAsync(Guid roomId, Guid memberId, CancellationToken ct = default);

    /// <summary>Closes a channel to new messages, or reopens it.</summary>
    Task<OpStatus> SetClosedAsync(Guid roomId, bool isClosed, CancellationToken ct = default);
}
