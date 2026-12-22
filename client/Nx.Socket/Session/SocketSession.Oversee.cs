// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Chat.Oversee;
using Nx.Contracts.Chat.Oversee.C2S;
using Nx.Contracts.Chat.Oversee.S2C;
using Nx.Contracts.Common;
using Nx.Socket.Chat;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <summary>Lists a keyset page of non-member channels reviewable in oversee mode (audited server-side).</summary>
    public async Task<OverseeRoomsOutcome> ListOverseeRoomsAsync(
        Guid afterRoomId,
        int limit = 50,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<ListOverseeRooms> lease = PacketFactory<ListOverseeRooms>.Acquire();
        lease.Value.AfterRoomId = afterRoomId;
        lease.Value.Limit = limit;

        using ListOverseeRoomsReply reply = await this
            .RequestAsync<ListOverseeRoomsReply>(lease.Value, DefaultRequestTimeoutMs, ct)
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
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<ReadOverseeRoomHistory> lease = PacketFactory<ReadOverseeRoomHistory>.Acquire();
        lease.Value.RoomId = roomId;
        lease.Value.BeforeRoomSeq = beforeRoomSeq;
        lease.Value.Limit = limit;

        using ReadOverseeRoomHistoryReply reply = await this
            .RequestAsync<ReadOverseeRoomHistoryReply>(lease.Value, DefaultRequestTimeoutMs, ct)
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
            ? new OverseeHistoryOutcome(reply.Status, reply.RoomId, reply.HasMore, CopyMessages(reply.Messages))
            : new OverseeHistoryOutcome(reply.Status, reply.RoomId, false, []);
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
                wire.IsArchived);
        }

        return snapshots;
    }
}
