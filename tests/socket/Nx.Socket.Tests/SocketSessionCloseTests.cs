// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionCloseTests
{
    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(30);

    // Under the 30 s that Nalix gives a dial or a handshake: within this, it was dispose that ended the attempt.
    private static readonly TimeSpan s_prompt = TimeSpan.FromSeconds(15);

    [Fact]
    public void APinnedSession_HasResumeOff()
    {
        SocketSession session = Session(new Uri("ws://127.0.0.1:1/ws/"));

        Assert.False(session.Transport.ResumeEnabled);
    }

    [Fact]
    public async Task DisposeBeforeTheSwap_WaitsForTheConnect_WhichOpensNothing()
    {
        using StalledServer server = new();
        SocketSession session = Session(server.Uri);
        Hold hold = new();
        int dials = 0;
        session.StageReached = stage =>
        {
            if (stage == SocketSession.ConnectStage.Dialing)
            {
                _ = Interlocked.Increment(ref dials);
            }

            return stage == SocketSession.ConnectStage.Renewing ? hold.WaitAsync() : Task.CompletedTask;
        };
        Task connect = session.ConnectAndNegotiateAsync();
        await hold.Reached.WaitAsync(s_patience).ConfigureAwait(true);

        Task dispose = session.DisposeAsync().AsTask();

        // Not done while a connect of this session is still under way.
        _ = await Assert.ThrowsAsync<TimeoutException>(() => dispose.WaitAsync(TimeSpan.FromMilliseconds(500))).ConfigureAwait(true);
        hold.Release();
        await dispose.WaitAsync(s_patience).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => connect).ConfigureAwait(true);
        Assert.Equal(0, dials);
        Assert.Equal(0, server.Accepted);
    }

    [Fact]
    public async Task DisposeWithASecondConnectWaiting_EndsItAtOnce_AndNoDisposeReturnsBeforeTheFirstHasEnded()
    {
        using StalledServer server = new();
        SocketSession session = Session(server.Uri);
        Hold hold = new();
        session.StageReached = stage => stage == SocketSession.ConnectStage.Renewing ? hold.WaitAsync() : Task.CompletedTask;
        Task first = session.ConnectAndNegotiateAsync();
        await hold.Reached.WaitAsync(s_patience).ConfigureAwait(true);
        Task second = session.ConnectAndNegotiateAsync();

        Task dispose = session.DisposeAsync().AsTask();
        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => second.WaitAsync(s_patience)).ConfigureAwait(true);
        Task again = session.DisposeAsync().AsTask();

        _ = await Assert.ThrowsAsync<TimeoutException>(() => again.WaitAsync(TimeSpan.FromMilliseconds(500))).ConfigureAwait(true);
        Assert.False(dispose.IsCompleted);
        hold.Release();
        await Task.WhenAll(dispose, again).WaitAsync(s_patience).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => first).ConfigureAwait(true);
        Assert.Equal(0, server.Accepted);
    }

    [Fact]
    public async Task ACallerThatCancelledAConnectAsTheSessionClosed_GetsItsOwnCancellation()
    {
        SocketSession session = Session(new Uri("ws://127.0.0.1:1/ws/"));
        Hold hold = new();
        session.StageReached = stage => stage == SocketSession.ConnectStage.Renewing ? hold.WaitAsync() : Task.CompletedTask;
        using CancellationTokenSource stop = new();
        Task connect = session.ConnectAndNegotiateAsync(stop.Token);
        await hold.Reached.WaitAsync(s_patience).ConfigureAwait(true);

        await stop.CancelAsync().ConfigureAwait(true);
        Task dispose = session.DisposeAsync().AsTask();
        hold.Release();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect.WaitAsync(s_patience)).ConfigureAwait(true);
        await dispose.WaitAsync(s_patience).ConfigureAwait(true);
    }

    [Fact]
    public async Task AConnectAfterDispose_IsRefused_AndOpensNothing()
    {
        using StalledServer server = new();
        SocketSession session = Session(server.Uri);
        await session.DisposeAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => session.ConnectAndNegotiateAsync()).ConfigureAwait(true);

        Assert.Equal(0, server.Accepted);
    }

    [Fact]
    public async Task DisposeWhileTheServerHasNotAnsweredTheUpgrade_EndsTheAttempt()
    {
        using SilentServer server = new();
        SocketSession session = Session(server.Uri);
        Task connect = session.ConnectAndNegotiateAsync();
        await server.Asked.WaitAsync(s_patience).ConfigureAwait(true);

        await session.DisposeAsync().AsTask().WaitAsync(s_prompt).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => connect.WaitAsync(s_patience)).ConfigureAwait(true);
        await server.Closed.WaitAsync(s_patience).ConfigureAwait(true);
        Assert.False(session.IsNegotiated);
        Assert.False(session.IsAuthenticated);
    }

    [Fact]
    public async Task ACallerThatCancelsWhileTheUpgradeIsUnanswered_GetsItsCancellation_AndNothingStaysOpen()
    {
        using SilentServer server = new();
        SocketSession session = Session(server.Uri);
        await using ConfiguredAsyncDisposable scope = session.ConfigureAwait(true);
        using CancellationTokenSource stop = new();
        Task connect = session.ConnectAndNegotiateAsync(stop.Token);
        await server.Asked.WaitAsync(s_patience).ConfigureAwait(true);

        await stop.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect.WaitAsync(s_prompt)).ConfigureAwait(true);
        await server.Closed.WaitAsync(s_prompt).ConfigureAwait(true);
    }

    [Fact]
    public async Task DisposeDuringAHandshakeTheServerNeverAnswers_ClosesTheConnection()
    {
        using StalledServer server = new();
        SocketSession session = Session(server.Uri);
        Task connect = session.ConnectAndNegotiateAsync();
        await UntilAsync(() => server.Received == 1).ConfigureAwait(true);

        await session.DisposeAsync().AsTask().WaitAsync(s_prompt).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => connect.WaitAsync(s_patience)).ConfigureAwait(true);
        await UntilAsync(() => server.Closed == 1).ConfigureAwait(true);
        Assert.Equal(1, server.Accepted);
    }

    private static SocketSession Session(Uri uri)
        => new(new SocketSessionOptions { WebSocketUri = uri, ServerPublicKeyHex = new string('a', 64) });

    private static async Task UntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = new(s_patience);
        while (!condition())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token).ConfigureAwait(true);
        }
    }

    /// <summary>Holds a connect where it is until the test lets it go.</summary>
    private sealed class Hold
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reached => _reached.Task;

        public Task WaitAsync()
        {
            _ = _reached.TrySetResult();
            return _released.Task;
        }

        public void Release() => _ = _released.TrySetResult();
    }

    /// <summary>A server that takes the TCP connection and reads the upgrade request, but never answers it.</summary>
    private sealed class SilentServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public SilentServer()
        {
            _listener.Start();
            this.Uri = new Uri($"ws://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/ws/");
            _ = this.ServeAsync();
        }

        public Uri Uri { get; }

        public Task Asked => _asked.Task;

        public Task Closed => _closed.Task;

        public void Dispose() => _listener.Dispose();

        private async Task ServeAsync()
        {
            try
            {
                using TcpClient client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                byte[] buffer = new byte[4096];
                NetworkStream stream = client.GetStream();
                while (await stream.ReadAsync(buffer).ConfigureAwait(false) > 0)
                {
                    _ = _asked.TrySetResult();
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
                // A reset is an end of the connection too.
            }

            _ = _closed.TrySetResult();
        }
    }
}
