// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Socket.Tests.Connection;

public sealed class SocketSessionCloseTests
{
    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(30);

    // Under the 30 s that Nalix gives a dial or a handshake: within this, the attempt did not wait for either.
    private static readonly TimeSpan s_prompt = TimeSpan.FromSeconds(15);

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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADialNobodyWantsAnyMore_EndsAtOnceForItsCaller_AndIsClosedWithoutAFrameWhenItOpens(bool dispose)
    {
        using StalledServer server = new(holdUpgrade: true);
        SocketSession session = Session(server.Uri);
        await using ConfiguredAsyncDisposable scope = session.ConfigureAwait(true);
        using CancellationTokenSource stop = new();
        Task connect = session.ConnectAndNegotiateAsync(stop.Token);
        await server.Asked.WaitAsync(s_patience).ConfigureAwait(true);

        if (dispose)
        {
            await session.DisposeAsync().AsTask().WaitAsync(s_prompt).ConfigureAwait(true);
            _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => connect.WaitAsync(s_prompt)).ConfigureAwait(true);
        }
        else
        {
            await stop.CancelAsync().ConfigureAwait(true);
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect.WaitAsync(s_prompt)).ConfigureAwait(true);
        }

        server.Accept();
        await UntilAsync(() => server.Closed == 1).ConfigureAwait(true);
        Assert.Equal(0, server.Received);
    }

    [Fact]
    public async Task AnAbandonedDialThatFails_IsNotAnUnobservedException()
    {
        // The status is this test's own, so that no other test's exception can be taken for it.
        const int Status = 418;
        int unobserved = 0;
        void Count(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            if (e.Exception.ToString().Contains("'418'", StringComparison.Ordinal))
            {
                _ = Interlocked.Increment(ref unobserved);
            }
        }

        TaskScheduler.UnobservedTaskException += Count;
        try
        {
            using StalledServer server = new(holdUpgrade: true);
            await AbandonADialAsync(server).ConfigureAwait(true);

            server.Refuse(Status);

            // Nothing signals that a task went unobserved but its finalizer, so give it every chance to run.
            for (int i = 0; i < 40; i++)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50)).ConfigureAwait(true);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.Equal(0, Volatile.Read(ref unobserved));
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Count;
        }
    }

    // In its own method, so that nothing of the test keeps the dial reachable.
    private static async Task AbandonADialAsync(StalledServer server)
    {
        SocketSession session = Session(server.Uri);
        Task connect = session.ConnectAndNegotiateAsync();
        await server.Asked.WaitAsync(s_patience).ConfigureAwait(true);
        await session.DisposeAsync().AsTask().WaitAsync(s_prompt).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => connect.WaitAsync(s_patience)).ConfigureAwait(true);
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
}
