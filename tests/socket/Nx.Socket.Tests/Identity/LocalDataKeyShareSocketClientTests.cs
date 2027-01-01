// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Sessions;
using Xunit;

namespace Nx.Socket.Tests.Identity;

public sealed class LocalDataKeyShareSocketClientTests
{
    [Fact]
    public async Task AValueOfTheRightLength_IsReceivedAsACopy_AndTheReplyIsZeroed()
    {
        byte[] onTheReply = [.. Enumerable.Repeat((byte)5, 32)];

        using GetLocalDataKeyShareReply reply = Reply(OpStatus.Ok, onTheReply);
        LocalDataKeyShareOutcome outcome = await AskAsync(reply);

        Assert.Equal(LocalDataKeyShareResult.Received, outcome.Result);
        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(Enumerable.Repeat((byte)5, 32), outcome.KeyShare);
        Assert.All(onTheReply, static b => Assert.Equal(0, b));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    public async Task AValueOfAnotherLength_IsAMalformedReply(int length)
    {
        using GetLocalDataKeyShareReply reply = Reply(OpStatus.Ok, new byte[length]);
        LocalDataKeyShareOutcome outcome = await AskAsync(reply);

        Assert.Equal(LocalDataKeyShareResult.MalformedReply, outcome.Result);
        Assert.Empty(outcome.KeyShare);
    }

    [Fact]
    public async Task AValueOfOnlyZeros_IsAMalformedReply()
    {
        using GetLocalDataKeyShareReply reply = Reply(OpStatus.Ok, new byte[32]);
        LocalDataKeyShareOutcome outcome = await AskAsync(reply);

        Assert.Equal(LocalDataKeyShareResult.MalformedReply, outcome.Result);
        Assert.Empty(outcome.KeyShare);
    }

    [Fact]
    public async Task AFailedStatus_IsARefusal_EvenWithBytes()
    {
        using GetLocalDataKeyShareReply reply = Reply(OpStatus.Forbidden, new byte[32]);
        LocalDataKeyShareOutcome outcome = await AskAsync(reply);

        Assert.Equal(LocalDataKeyShareResult.Refused, outcome.Result);
        Assert.Equal(OpStatus.Forbidden, outcome.Status);
        Assert.Empty(outcome.KeyShare);
    }

    [Fact]
    public async Task ATimeout_IsNoAnswer()
    {
        LocalDataKeyShareOutcome outcome = await AskAsync(new TimeoutException());

        Assert.Equal(LocalDataKeyShareResult.NoAnswer, outcome.Result);
        Assert.Empty(outcome.KeyShare);
    }

    [Fact]
    public async Task WithoutAConnection_ThereIsNoAnswer()
    {
        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = new Uri("ws://127.0.0.1:1/ws/"),
            ServerPublicKeyHex = new string('1', 64),
            Platform = ClientPlatform.Windows,
            Build = "test-share",
        });
        await using (session.ConfigureAwait(true))
        {
            LocalDataKeyShareOutcome outcome = await session.DeviceSessions.GetLocalDataKeyShareAsync().ConfigureAwait(true);

            Assert.Equal(LocalDataKeyShareResult.NoAnswer, outcome.Result);
        }
    }

    [Fact]
    public async Task TheCallersOwnCancellation_IsThrown()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();
        DeviceSessionSocketClient client = new(new Channel(new OperationCanceledException(cancelled.Token)));

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetLocalDataKeyShareAsync(cancelled.Token));
    }

    private static GetLocalDataKeyShareReply Reply(OpStatus status, byte[] share) => new() { Status = status, KeyShare = share };

    private static Task<LocalDataKeyShareOutcome> AskAsync(object answer)
        => new DeviceSessionSocketClient(new Channel(answer)).GetLocalDataKeyShareAsync();

    private sealed class Channel(object answer) : ISocketRequestChannel
    {
        public ValueTask<TResponse> RequestAsync<TResponse>(IPacket request, int timeoutMs, CancellationToken ct)
            where TResponse : class, IPacket, IPacketStaticOpcode
            => answer is Exception failure
                ? ValueTask.FromException<TResponse>(failure)
                : ValueTask.FromResult((TResponse)answer);

        public ValueTask<TResponse> RequestIdempotentAsync<TResponse>(IPacket request, int timeoutMs, CancellationToken ct)
            where TResponse : class, IPacket, IPacketStaticOpcode
            => throw new NotSupportedException();

        public Task<OpStatus> SendMutationAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest>(
            Action<TRequest> populate,
            CancellationToken ct,
            int timeoutMs = 10_000)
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

        public IDisposable Subscribe<TPacket>(Action<TPacket> callback)
            where TPacket : class, IPacket, IPacketStaticOpcode
            => throw new NotSupportedException();

        public void ThrowIfDisposed()
        {
        }

        public void MarkAuthenticated()
        {
        }
    }
}
