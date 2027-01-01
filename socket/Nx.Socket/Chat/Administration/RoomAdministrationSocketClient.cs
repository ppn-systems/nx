// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Administration.C2S;
using Nx.Contracts.Chat.Administration.S2C;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;

namespace Nx.Socket.Chat.Administration;

/// <summary>Administration of channels.</summary>
internal sealed class RoomAdministrationSocketClient : IRoomAdministrationSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public RoomAdministrationSocketClient(ISocketRequestChannel channel) => _channel = channel;

    public async Task<AdministeredRoomsOutcome> ListRoomsAsync(
        string query,
        AdministeredRoomKindFilter kind,
        AdministeredRoomFilter filter,
        Guid afterRoomId,
        int limit = 50,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        _channel.ThrowIfDisposed();

        using PacketScope<ListAdministeredRooms> lease = PacketFactory<ListAdministeredRooms>.Acquire();
        lease.Value.Query = query;
        lease.Value.Kind = kind;
        lease.Value.Filter = filter;
        lease.Value.AfterRoomId = afterRoomId;
        lease.Value.Limit = limit;

        using ListAdministeredRoomsReply reply = await _channel
            .RequestAsync<ListAdministeredRoomsReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        if (reply.Status != OpStatus.Ok || reply.Rooms is null)
        {
            return new AdministeredRoomsOutcome(reply.Status, [], false);
        }

        AdministeredRoomSnapshot[] rooms = new AdministeredRoomSnapshot[reply.Rooms.Length];
        for (int i = 0; i < rooms.Length; i++)
        {
            AdministeredRoomWire wire = reply.Rooms[i];
            rooms[i] = new AdministeredRoomSnapshot(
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
                wire.HasLegalHold);
        }

        return new AdministeredRoomsOutcome(reply.Status, rooms, reply.HasMore);
    }

    public async Task<AdministeredRoomMembersOutcome> ListMembersAsync(
        Guid roomId,
        string query,
        Guid afterMemberId,
        RoomMemberRole afterRole,
        int limit = 50,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        _channel.ThrowIfDisposed();

        using PacketScope<ListAdministeredRoomMembers> lease = PacketFactory<ListAdministeredRoomMembers>.Acquire();
        lease.Value.RoomId = roomId;
        lease.Value.Query = query;
        lease.Value.AfterMemberId = afterMemberId;
        lease.Value.AfterRole = afterRole;
        lease.Value.Limit = limit;

        using ListAdministeredRoomMembersReply reply = await _channel
            .RequestAsync<ListAdministeredRoomMembersReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        if (reply.Status != OpStatus.Ok || reply.Members is null)
        {
            return new AdministeredRoomMembersOutcome(reply.Status, [], false);
        }

        RoomMemberSnapshot[] members = new RoomMemberSnapshot[reply.Members.Length];
        for (int i = 0; i < members.Length; i++)
        {
            RoomMemberWire wire = reply.Members[i];
            members[i] = new RoomMemberSnapshot(wire.MemberId, wire.DisplayName ?? string.Empty, wire.Role, wire.AvatarObjectId);
        }

        return new AdministeredRoomMembersOutcome(reply.Status, members, reply.HasMore);
    }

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
