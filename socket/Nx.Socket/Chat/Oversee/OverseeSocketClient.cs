// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
    public Task<OverseeRoomsOutcome> ListOverseeRoomsAsync(
        Guid afterRoomId,
        int limit = 50,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListOverseeRooms, ListOverseeRoomsReply, OverseeRoomsOutcome>(
            packet =>
            {
                packet.AfterRoomId = afterRoomId;
                packet.Limit = limit;
            },
            static reply => ToOverseeRoomsOutcome(reply),
            ct,
            RequestRetryMode.None);

    /// <summary>Reads a page of a non-member channel's history in oversee mode (audited server-side, in-memory only here).</summary>
    public Task<OverseeHistoryOutcome> ReadOverseeRoomHistoryAsync(
        Guid roomId,
        long beforeRoomSeq,
        int limit = 50,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<ReadOverseeRoomHistory, ReadOverseeRoomHistoryReply, OverseeHistoryOutcome>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.BeforeRoomSeq = beforeRoomSeq;
                packet.Limit = limit;
            },
            static reply => ToOverseeHistoryOutcome(reply),
            ct,
            RequestRetryMode.None);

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

    private static OverseeRoomSnapshot[] CopyOverseeRooms(OverseeRoomWire[]? rooms)
        => rooms is null
            ? []
            : [.. rooms.Select(static wire => new OverseeRoomSnapshot(
                wire.RoomId,
                wire.Kind,
                wire.Name ?? string.Empty,
                wire.Topic ?? string.Empty,
                wire.LastSeq,
                wire.MemberCount,
                wire.IsDeleted))];
}
