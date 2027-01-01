// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Xunit;

namespace Nx.Socket.Tests.Chat;

/// <summary>What the room timeline subscription copies out of the pushed packet.</summary>
public sealed class RoomTimelineSubscriptionTests
{
    [Fact]
    public void SubscribeRoomTimeline_HandsOnTheWriterOfTheQuotedMessage()
    {
        Guid quotedSender = Guid.CreateVersion7();
        using PushChannel channel = new();
        ChatTimelinePush? received = null;
        using IDisposable subscription = new ChatMessageSocketClient(channel).SubscribeRoomTimeline(push => received = push);
        using RoomTimelineEvent sent = new() { QuotedSenderMemberId = quotedSender, Message = new MessageWire() };
        using RoomTimelineEvent copy = RoomTimelineEvent.Deserialize(sent.Serialize());

        channel.Deliver!(copy);

        Assert.Equal(quotedSender, received!.QuotedSenderMemberId);
    }

    private sealed class PushChannel : ISocketRequestChannel, IDisposable
    {
        public Action<RoomTimelineEvent>? Deliver { get; private set; }

        public IDisposable Subscribe<TPacket>(Action<TPacket> callback)
            where TPacket : class, IPacket, IPacketStaticOpcode
        {
            this.Deliver = (Action<RoomTimelineEvent>)(object)callback;
            return new Handle();
        }

        public void Dispose()
        {
        }

        public ValueTask<TResponse> RequestAsync<TResponse>(IPacket request, int timeoutMs, CancellationToken ct)
            where TResponse : class, IPacket, IPacketStaticOpcode
            => throw new NotSupportedException();

        public ValueTask<TResponse> RequestIdempotentAsync<TResponse>(IPacket request, int timeoutMs, CancellationToken ct)
            where TResponse : class, IPacket, IPacketStaticOpcode
            => throw new NotSupportedException();

        public Task<OpStatus> SendMutationAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest>(
            Action<TRequest> populate,
            CancellationToken ct,
            int timeoutMs = 0)
            where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
            => throw new NotSupportedException();

        public Task<TResult> RequestPooledAsync<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TReply,
            TResult>(
            Action<TRequest> populate,
            Func<TReply, TResult> map,
            CancellationToken ct,
            RequestRetryMode retry = RequestRetryMode.None)
            where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
            where TReply : class, IPacket, IPacketStaticOpcode, IDisposable
            => throw new NotSupportedException();

        private sealed class Handle : IDisposable
        {
            public void Dispose()
            {
            }
        }

        public void ThrowIfDisposed()
        {
        }

        public void MarkAuthenticated()
        {
        }
    }
}
