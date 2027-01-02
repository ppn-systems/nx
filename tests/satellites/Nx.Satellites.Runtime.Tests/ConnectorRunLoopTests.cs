// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence;
using Nx.Satellites.Runtime.Hosting;
using Nx.Satellites.TestDoubles;
using Xunit;

namespace Nx.Satellites.Runtime.Tests;

public sealed class ConnectorRunLoopTests
{
    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Run_ListensOnTheGivenChannels_AndRunsThePeriodicSweep()
    {
        FakeTimeProvider time = new();
        IPostgresNotificationListener listener = Substitute.For<IPostgresNotificationListener>();
        IReadOnlyList<string>? seen = null;
        _ = listener.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<Func<string, string, CancellationToken, Task>>(), Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                seen = call.Arg<IReadOnlyList<string>>();
                return Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>());
            });
        using SemaphoreSlim sweeps = new(0);
        using CancellationTokenSource cts = new();
        ConnectorRunLoop loop = new(
            listener,
            ["a_channel", "b_channel"],
            (_, _, _) => Task.CompletedTask,
            sweepToken =>
            {
                sweepToken.ThrowIfCancellationRequested();
                _ = sweeps.Release();
                return Task.CompletedTask;
            },
            s_interval,
            time,
            NullLogger.Instance,
            () => Task.CompletedTask);

        Task run = loop.RunAsync(cts.Token);
        time.Advance(s_interval);
        Assert.True(await sweeps.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true));
        await cts.CancelAsync().ConfigureAwait(true);
        await run.ConfigureAwait(true);

        Assert.Equal(["a_channel", "b_channel"], seen);
    }

    [Fact]
    public async Task CatchUpDuringAPeriodicSweep_WaitsForItsTurn()
    {
        FakeTimeProvider time = new();
        using CancellationTokenSource cts = new();
        Func<CancellationToken, Task>? catchUp = null;
        IPostgresNotificationListener listener = Substitute.For<IPostgresNotificationListener>();
        _ = listener.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<Func<string, string, CancellationToken, Task>>(), Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                catchUp = call.Arg<Func<CancellationToken, Task>>();
                return Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>());
            });
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int sweeps = 0;
        ConnectorRunLoop loop = new(
            listener,
            ["c"],
            (_, _, _) => Task.CompletedTask,
            sweepToken =>
            {
                sweepToken.ThrowIfCancellationRequested();
                _ = Interlocked.Increment(ref sweeps);
                _ = entered.TrySetResult();
                return release.Task;
            },
            s_interval,
            time,
            NullLogger.Instance,
            () => Task.CompletedTask);

        Task run = loop.RunAsync(cts.Token);
        time.Advance(s_interval);
        await entered.Task.WaitAsync(s_wait).ConfigureAwait(true);
        Task second = catchUp!(cts.Token);

        Assert.Equal(1, Volatile.Read(ref sweeps));

        release.SetResult();
        await second.WaitAsync(s_wait).ConfigureAwait(true);
        Assert.Equal(2, Volatile.Read(ref sweeps));
        await cts.CancelAsync().ConfigureAwait(true);
        await run.WaitAsync(s_wait).ConfigureAwait(true);
    }

    [Fact]
    public async Task Shutdown_WaitsForWhenIdleWithinTheBudget()
    {
        FakeTimeProvider time = new();
        using CancellationTokenSource cts = new();
        TaskCompletionSource idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConnectorRunLoop loop = this.Loop(
            time,
            () =>
            {
                waiting.SetResult();
                return idle.Task;
            });
        await cts.CancelAsync().ConfigureAwait(true);

        Task run = loop.RunAsync(cts.Token);
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        time.Advance(ShutdownTiming.RunBudget - TimeSpan.FromSeconds(1));
        Assert.False(run.IsCompleted);

        idle.SetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
    }

    [Fact]
    public async Task Shutdown_StopsWaitingAtTheBudget_WithoutThrowing()
    {
        FakeTimeProvider time = new();
        using CancellationTokenSource cts = new();
        TaskCompletionSource waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConnectorRunLoop loop = this.Loop(
            time,
            () =>
            {
                waiting.SetResult();
                return new TaskCompletionSource().Task;
            });
        await cts.CancelAsync().ConfigureAwait(true);

        Task run = loop.RunAsync(cts.Token);
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        // The budget timer is registered right after whenIdle returns; advance the fake clock until it fires (no real sleeping).
        long started = Stopwatch.GetTimestamp();
        while (!run.IsCompleted)
        {
            Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(30), "The loop did not stop at its budget within 30 s.");
            time.Advance(ShutdownTiming.RunBudget);
            await Task.Yield();
        }

        await run.ConfigureAwait(true);
    }

    [Theory]
    [InlineData(true, "InvalidOperationException")]
    [InlineData(false, "none")]
    public async Task ListenerThatEndsBeforeTheStop_IsLoggedOnceAtOnce_AndTheSweepGoesOn(bool fails, string errorType)
    {
        FakeTimeProvider time = new();
        using CancellationTokenSource cts = new();
        CapturingLogger logger = new();
        TaskCompletionSource listening = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IPostgresNotificationListener listener = Substitute.For<IPostgresNotificationListener>();
        _ = listener.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<Func<string, string, CancellationToken, Task>>(), Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(listening.Task);
        using SemaphoreSlim sweeps = new(0);
        ConnectorRunLoop loop = new(
            listener,
            ["c"],
            (_, _, _) => Task.CompletedTask,
            sweepToken =>
            {
                sweepToken.ThrowIfCancellationRequested();
                _ = sweeps.Release();
                return Task.CompletedTask;
            },
            s_interval,
            time,
            logger,
            () => Task.CompletedTask);
        Task run = loop.RunAsync(cts.Token);

        if (fails)
        {
            listening.SetException(new InvalidOperationException("secret-detail"));
        }
        else
        {
            listening.SetResult();
        }

        long started = Stopwatch.GetTimestamp();
        while (logger.Lines.Count == 0)
        {
            Assert.True(Stopwatch.GetElapsedTime(started) < s_wait, "Nothing was logged.");
            await Task.Yield();
        }

        time.Advance(s_interval);
        Assert.True(await sweeps.WaitAsync(s_wait).ConfigureAwait(true));
        Assert.False(run.IsCompleted);

        await cts.CancelAsync().ConfigureAwait(true);
        await run.WaitAsync(s_wait).ConfigureAwait(true);
        Assert.Equal($"Notification listener ended before the stop ({errorType}); only the periodic sweep finds new work until the connector restarts.", Assert.Single(logger.Lines));
    }

    [Fact]
    public async Task ListenerThatRunsOutOfMemory_IsLoggedAtOnce_AndStillFailsTheRunAtTheStop()
    {
        FakeTimeProvider time = new();
        using CancellationTokenSource cts = new();
        CapturingLogger logger = new();
        IPostgresNotificationListener listener = Substitute.For<IPostgresNotificationListener>();
        _ = listener.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<Func<string, string, CancellationToken, Task>>(), Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InsufficientMemoryException()));
        ConnectorRunLoop loop = new(
            listener, ["c"], (_, _, _) => Task.CompletedTask, _ => Task.CompletedTask, s_interval, time, logger, () => Task.CompletedTask);

        Task run = loop.RunAsync(cts.Token);
        long started = Stopwatch.GetTimestamp();
        while (logger.Lines.Count == 0)
        {
            Assert.True(Stopwatch.GetElapsedTime(started) < s_wait, "Nothing was logged.");
            await Task.Yield();
        }

        Assert.False(run.IsCompleted);
        await cts.CancelAsync().ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<InsufficientMemoryException>(() => run.WaitAsync(s_wait)).ConfigureAwait(true);
        Assert.Contains(nameof(InsufficientMemoryException), Assert.Single(logger.Lines), StringComparison.Ordinal);
    }

    [Fact]
    public void ListenerErrorObserver_ReportsOnlyTheExceptionTypeName()
    {
        CapturingLogger logger = new();
        Action<Exception> observer = ConnectorRunLoop.ListenerErrorObserver(logger);

        observer(new InvalidOperationException("secret-detail"));

        Assert.Equal("Notification listener failed (InvalidOperationException); it reconnects with backoff.", Assert.Single(logger.Lines));
    }

    [Fact]
    public void SweepStepFailed_NamesTheStepAndTheExceptionTypeOnly()
    {
        CapturingLogger logger = new();

        ConnectorRunLoop.SweepStepFailed(logger, "restore", new InvalidOperationException("secret-detail"));

        Assert.Equal("Sweep step restore failed (InvalidOperationException); the rest of the sweep continues.", Assert.Single(logger.Lines));
    }

    [Fact]
    public async Task PeriodicSweepThatThrows_IsLoggedByTheLoop_WithItsTypeOnly()
    {
        FakeTimeProvider time = new();
        using CancellationTokenSource cts = new();
        CapturingLogger logger = new();
        IPostgresNotificationListener listener = Substitute.For<IPostgresNotificationListener>();
        _ = listener.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<Func<string, string, CancellationToken, Task>>(), Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>()));
        ConnectorRunLoop loop = new(
            listener, ["c"], (_, _, _) => Task.CompletedTask, _ => throw new InvalidOperationException("secret-detail"), s_interval, time, logger, () => Task.CompletedTask);

        Task run = loop.RunAsync(cts.Token);
        time.Advance(s_interval);
        long started = Stopwatch.GetTimestamp();
        while (logger.Lines.Count == 0)
        {
            Assert.True(Stopwatch.GetElapsedTime(started) < s_wait, "Nothing was logged.");
            await Task.Yield();
        }

        await cts.CancelAsync().ConfigureAwait(true);
        await run.WaitAsync(s_wait).ConfigureAwait(true);
        Assert.Equal("Sweep failed (InvalidOperationException).", logger.Lines[0]);
    }

    private ConnectorRunLoop Loop(FakeTimeProvider time, Func<Task> whenIdle)
    {
        IPostgresNotificationListener listener = Substitute.For<IPostgresNotificationListener>();
        _ = listener.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<Func<string, string, CancellationToken, Task>>(), Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>()));
        return new ConnectorRunLoop(listener, ["c"], (_, _, _) => Task.CompletedTask, _ => Task.CompletedTask, s_interval, time, NullLogger.Instance, whenIdle);
    }
}
