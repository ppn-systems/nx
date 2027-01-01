// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Chat.Oversee;
using Nx.Contracts.Chat.Oversee.C2S;
using Nx.Contracts.Chat.Oversee.S2C;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;

namespace Nx.Socket.Chat.Oversee;

/// <summary>Read-only audited oversee.</summary>
internal sealed class OverseeSocketClient : IOverseeSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public OverseeSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <summary>Lists a keyset page of non-member channels reviewable in oversee mode (audited server-side).</summary>
    public async Task<OverseeRoomsOutcome> ListOverseeRoomsAsync(
        Guid afterRoomId,
        int limit = 50,
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<ListOverseeRooms> lease = PacketFactory<ListOverseeRooms>.Acquire();
        lease.Value.AfterRoomId = afterRoomId;
        lease.Value.Limit = limit;

        using ListOverseeRoomsReply reply = await _channel
            .RequestAsync<ListOverseeRoomsReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return ToOverseeRoomsOutcome(reply);
    }

    /// <summary>Reads a page of a non-member channel's history in oversee mode (audited server-side, in-memory only here).</summary>
    public async Task<OverseeHistoryOutcome> ReadOverseeRoomHistoryAsync(
        Guid roomId,
        long beforeRoomSeq,
        int limit = 50,
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<ReadOverseeRoomHistory> lease = PacketFactory<ReadOverseeRoomHistory>.Acquire();
        lease.Value.RoomId = roomId;
        lease.Value.BeforeRoomSeq = beforeRoomSeq;
        lease.Value.Limit = limit;

        using ReadOverseeRoomHistoryReply reply = await _channel
            .RequestAsync<ReadOverseeRoomHistoryReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return ToOverseeHistoryOutcome(reply);
    }

    /// <summary>Maps a pooled reply to an immutable outcome; any non-<c>Ok</c> status is surfaced as-is with no data.</summary>
    internal static OverseeRoomsOutcome ToOverseeRoomsOutcome(ListOverseeRoomsReply reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        return reply.Status == OpStatus.Ok
            ? new OverseeRoomsOutcome(reply.Status, reply.HasMore, CopyOverseeRooms(reply.Rooms))
            : new OverseeRoomsOutcome(reply.Status, false, []);
    }

    /// <summary>Maps a pooled reply to an immutable outcome; any non-<c>Ok</c> status is surfaced as-is with no data.</summary>
    internal static OverseeHistoryOutcome ToOverseeHistoryOutcome(ReadOverseeRoomHistoryReply reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        return reply.Status == OpStatus.Ok
            ? new OverseeHistoryOutcome(reply.Status, reply.HasMore, ChatMessageMapper.CopyMessages(reply.Messages))
            : new OverseeHistoryOutcome(reply.Status, false, []);
    }

    private static IReadOnlyList<OverseeRoomSnapshot> CopyOverseeRooms(OverseeRoomWire[]? rooms)
    {
        if (rooms is null || rooms.Length == 0)
        {
            return [];
        }

        OverseeRoomSnapshot[] snapshots = new OverseeRoomSnapshot[rooms.Length];
        for (int i = 0; i < rooms.Length; i++)
        {
            OverseeRoomWire wire = rooms[i];
            snapshots[i] = new OverseeRoomSnapshot(
                wire.RoomId,
                wire.Kind,
                wire.Name ?? string.Empty,
                wire.Topic ?? string.Empty,
                wire.LastSeq,
                wire.MemberCount,
                wire.IsDeleted);
        }

        return snapshots;
    }
}
