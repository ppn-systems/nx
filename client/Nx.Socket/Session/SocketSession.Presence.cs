// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Chat.C2S;
using Nx.Contracts.Chat.S2C;
using Nx.Contracts.Common;
using Nx.Socket.Chat;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <summary>Announces that the caller started or stopped typing in a room (ephemeral, never persisted).</summary>
    public async Task<OpStatus> SetTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<SetTyping> lease = PacketFactory<SetTyping>.Acquire();
        PopulateSetTyping(lease.Value, roomId, isTyping);

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return reply.Status;
    }

    /// <summary>Loads the other members' read positions for a room (identities only in small rooms).</summary>
    public Task<RoomReadStatesOutcome> GetRoomReadStatesAsync(Guid roomId, CancellationToken ct = default)
        => this.RequestPooledAsync<GetRoomReadStates, GetRoomReadStatesReply, RoomReadStatesOutcome>(
            req => req.RoomId = roomId,
            static reply => ToReadStatesOutcome(reply),
            ct,
            RequestRetryMode.Idempotent);

    /// <summary>Subscribes to unsolicited typing pushes, copying the pooled payload inside the callback.</summary>
    public IDisposable SubscribeRoomTyping(Action<RoomTypingPush> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        return this.Subscribe<RoomTypingEvent>(pkt => callback(ToTypingPush(pkt)));
    }

    /// <summary>Subscribes to unsolicited read-receipt pushes, copying the pooled payload inside the callback.</summary>
    public IDisposable SubscribeRoomReadReceipts(Action<RoomReadReceiptPush> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        return this.Subscribe<RoomReadReceiptEvent>(pkt => callback(ToReadReceiptPush(pkt)));
    }

    internal static void PopulateSetTyping(SetTyping request, Guid roomId, bool isTyping)
    {
        request.RoomId = roomId;
        request.IsTyping = isTyping;
    }

    /// <summary>Copies the pooled reply arrays so the outcome outlives the packet.</summary>
    internal static RoomReadStatesOutcome ToReadStatesOutcome(GetRoomReadStatesReply reply)
        => new(reply.Status, reply.ReceiptsEnabled, reply.IsAggregate, [.. reply.MemberIds], [.. reply.ReadSeqs]);

    internal static RoomTypingPush ToTypingPush(RoomTypingEvent packet)
        => new(packet.RoomId, packet.MemberId, packet.IsTyping);

    internal static RoomReadReceiptPush ToReadReceiptPush(RoomReadReceiptEvent packet)
        => new(packet.RoomId, packet.MemberId, packet.LastReadSeq);
}
