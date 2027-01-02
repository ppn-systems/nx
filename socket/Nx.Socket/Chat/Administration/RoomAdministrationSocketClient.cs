// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Administration.C2S;
using Nx.Contracts.Chat.Administration.S2C;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity;

namespace Nx.Socket.Chat.Administration;

/// <summary>Administration of channels.</summary>
internal sealed class RoomAdministrationSocketClient : IRoomAdministrationSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public RoomAdministrationSocketClient(ISocketRequestChannel channel) => _channel = channel;

    public Task<AdministeredRoomsOutcome> ListRoomsAsync(
        string query,
        AdministeredRoomKindFilter kind,
        AdministeredRoomFilter filter,
        Guid afterRoomId,
        int limit = 50,
        CancellationToken ct = default)
        => this.RequestRoomsAsync(query, kind, filter, afterRoomId, limit, page: 0, sort: default, descending: false, ct);

    public Task<AdministeredRoomsOutcome> ListRoomsPageAsync(
        string query,
        AdministeredRoomKindFilter kind,
        AdministeredRoomFilter filter,
        int page,
        AdministeredRoomSort sort = default,
        bool descending = false,
        int limit = 50,
        CancellationToken ct = default)
        => this.RequestRoomsAsync(query, kind, filter, Guid.Empty, limit, page, sort, descending, ct);

    private async Task<AdministeredRoomsOutcome> RequestRoomsAsync(
        string query,
        AdministeredRoomKindFilter kind,
        AdministeredRoomFilter filter,
        Guid afterRoomId,
        int limit,
        int page,
        AdministeredRoomSort sort,
        bool descending,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        return await _channel.RequestPooledAsync<ListAdministeredRooms, ListAdministeredRoomsReply, AdministeredRoomsOutcome>(
            packet =>
            {
                packet.Query = query;
                packet.Kind = kind;
                packet.Filter = filter;
                packet.AfterRoomId = afterRoomId;
                packet.Limit = limit;
                packet.Page = page;
                packet.Sort = sort;
                packet.Descending = descending;
            },
            static reply => ToRooms(reply),
            ct,
            RequestRetryMode.Idempotent).ConfigureAwait(false);
    }

    private static AdministeredRoomsOutcome ToRooms(ListAdministeredRoomsReply reply)
    {
        if (reply.Status != OpStatus.Ok || reply.Rooms is null)
        {
            return new AdministeredRoomsOutcome(reply.Status, [], false);
        }

        AdministeredRoomSnapshot[] rooms =
        [
            .. reply.Rooms.Select(static wire => new AdministeredRoomSnapshot(
                wire.RoomId,
                wire.Kind,
                wire.Name ?? string.Empty,
                wire.MemberCount,
                wire.OwnerCount,
                wire.OwnerNames is null ? [] : [.. wire.OwnerNames],
                wire.LastActivityDayUnixMs,
                wire.CreatedAtUnixMs,
                wire.IsClosed,
                wire.IsManaged,
                wire.HasLegalHold)),
        ];
        return new AdministeredRoomsOutcome(reply.Status, rooms, reply.HasMore)
        {
            Total = new PagedTotal(reply.Total, reply.TotalIsMore),
        };
    }

    public Task<AdministeredRoomMembersOutcome> ListMembersAsync(
        Guid roomId,
        string query,
        Guid afterMemberId,
        RoomMemberRole afterRole,
        int limit = 50,
        CancellationToken ct = default)
        => this.RequestMembersAsync(roomId, query, afterMemberId, afterRole, limit, page: 0, ct);

    public Task<AdministeredRoomMembersOutcome> ListMembersPageAsync(
        Guid roomId,
        string query,
        int page,
        int limit = 50,
        CancellationToken ct = default)
        => this.RequestMembersAsync(roomId, query, Guid.Empty, default, limit, page, ct);

    private async Task<AdministeredRoomMembersOutcome> RequestMembersAsync(
        Guid roomId,
        string query,
        Guid afterMemberId,
        RoomMemberRole afterRole,
        int limit,
        int page,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        return await _channel.RequestPooledAsync<ListAdministeredRoomMembers, ListAdministeredRoomMembersReply, AdministeredRoomMembersOutcome>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.Query = query;
                packet.AfterMemberId = afterMemberId;
                packet.AfterRole = afterRole;
                packet.Limit = limit;
                packet.Page = page;
            },
            static reply => ToMembers(reply),
            ct,
            RequestRetryMode.None).ConfigureAwait(false);
    }

    private static AdministeredRoomMembersOutcome ToMembers(ListAdministeredRoomMembersReply reply)
        => reply.Status != OpStatus.Ok || reply.Members is null
            ? new AdministeredRoomMembersOutcome(reply.Status, [], false)
            : new AdministeredRoomMembersOutcome(reply.Status, RoomSocketClient.CopyRoomMembers(reply.Members), reply.HasMore)
            {
                Total = new PagedTotal(reply.Total, reply.TotalIsMore),
            };

    public Task<OpStatus> SetRoleAsync(Guid roomId, Guid memberId, RoomMemberRole role, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetAdministeredRoomRole>(
            p =>
            {
                p.RoomId = roomId;
                p.MemberId = memberId;
                p.Role = role;
            },
            ct);

    public Task<OpStatus> AddMembersAsync(Guid roomId, Guid[] memberIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);
        return _channel.SendMutationAsync<AddAdministeredRoomMembers>(
            p =>
            {
                p.RoomId = roomId;
                p.MemberIds = memberIds;
            },
            ct);
    }

    public Task<OpStatus> RemoveMemberAsync(Guid roomId, Guid memberId, CancellationToken ct = default)
        => _channel.SendMutationAsync<RemoveAdministeredRoomMember>(
            p =>
            {
                p.RoomId = roomId;
                p.MemberId = memberId;
            },
            ct);

    public Task<OpStatus> SetClosedAsync(Guid roomId, bool isClosed, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetRoomClosed>(
            p =>
            {
                p.RoomId = roomId;
                p.IsClosed = isClosed;
            },
            ct);
}
