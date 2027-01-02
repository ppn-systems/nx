// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Administration;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Oversee;
using Nx.Socket.Chat.Polls;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Xunit;

namespace Nx.Socket.Tests.Connection;

/// <summary>Which requests are sent again after a reconnect or a rate limit.</summary>
public sealed class RequestRetryModeTests
{
    [Fact]
    public async Task ReadsAndSendsThatCarryTheirOwnKey_AreRepeated()
    {
        Channel channel = new();
        ChatMessageSocketClient messages = new(channel);
        PollSocketClient polls = new(channel);
        Guid room = Guid.CreateVersion7();

        _ = await messages.SendMessageAsync(room, Guid.CreateVersion7(), "x").ConfigureAwait(true);
        Assert.Equal(RequestRetryMode.Idempotent, channel.Take());
        _ = await messages.SyncRoomAsync(room, 0).ConfigureAwait(true);
        Assert.Equal(RequestRetryMode.Idempotent, channel.Take());
        _ = await messages.GetRoomHistoryAsync(room, 0).ConfigureAwait(true);
        Assert.Equal(RequestRetryMode.Idempotent, channel.Take());
        _ = await polls.CreatePollAsync(room, Guid.CreateVersion7(), "q", ["a", "b"], false, false, 0).ConfigureAwait(true);
        Assert.Equal(RequestRetryMode.Idempotent, channel.Take());
        _ = await polls.GetPollsAsync(room, []).ConfigureAwait(true);
        Assert.Equal(RequestRetryMode.Idempotent, channel.Take());
        _ = await polls.ListVotersAsync(room, Guid.CreateVersion7(), 0, Guid.Empty).ConfigureAwait(true);
        Assert.Equal(RequestRetryMode.Idempotent, channel.Take());
    }

    // A second try of one of these would write a second audit row.
    [Fact]
    public async Task AuditedReads_AreSentOnce()
    {
        Channel channel = new();
        OverseeSocketClient oversee = new(channel);
        Guid room = Guid.CreateVersion7();

        _ = await oversee.ListOverseeRoomsAsync(Guid.Empty).ConfigureAwait(true);
        Assert.Equal(RequestRetryMode.None, channel.Take());
        _ = await oversee.ReadOverseeRoomHistoryAsync(room, 0).ConfigureAwait(true);
        Assert.Equal(RequestRetryMode.None, channel.Take());
        _ = await new RoomAdministrationSocketClient(channel).ListMembersAsync(room, string.Empty, Guid.Empty, default).ConfigureAwait(true);
        Assert.Equal(RequestRetryMode.None, channel.Take());
    }

    // Keeps the retry mode of the last request and answers nothing.
    private sealed class Channel : ISocketRequestChannel
    {
        private RequestRetryMode? _retry;

        public RequestRetryMode? Take()
        {
            RequestRetryMode? taken = _retry;
            _retry = null;
            return taken;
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
        {
            _retry = retry;
            return Task.FromResult<TResult>(default!);
        }

        public IDisposable Subscribe<TPacket>(Action<TPacket> callback)
            where TPacket : class, IPacket, IPacketStaticOpcode
            => throw new NotSupportedException();

        public void ThrowIfDisposed()
        {
        }

        public void MarkAuthenticated() => throw new NotSupportedException();
    }
}
