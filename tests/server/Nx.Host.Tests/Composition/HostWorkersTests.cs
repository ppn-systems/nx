// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Nx.Host.Composition;
using Nx.Host.Internal;
using Xunit;

namespace Nx.Host.Tests.Composition;

public sealed class HostWorkersTests : IDisposable
{
    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(30);

    private readonly SignalLogger _log = new();
    private readonly FakeTimeProvider _time = new();

    public void Dispose() => _log.Dispose();

    [Fact]
    public async Task Worker_Failing_IsToldBeforeTheStop_AndTheOthersStillRun()
    {
        using CancellationTokenSource stop = new();
        TaskCompletionSource failing = new();
        using SemaphoreSlim passed = new(0);
        Task healthy = OrganizationLoop.RunAsync(_time, OrganizationLoop.Interval, _ => Task.FromResult(passed.Release()), stop.Token);
        using HostWorkers workers = new(null, _log, stop.Token, ("reminder", failing.Task), ("routing", healthy));
        Assert.True(await passed.WaitAsync(s_patience).ConfigureAwait(true));

        failing.SetException(new InvalidOperationException("SENTINEL row of a member"));

        Assert.True(await _log.Written.WaitAsync(s_patience).ConfigureAwait(true));
        string line = Assert.Single(_log.Entries);
        Assert.Contains("[Error] Background worker failed Worker=reminder ExceptionType=InvalidOperationException", line, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL", line, StringComparison.Ordinal);
        _time.Advance(OrganizationLoop.Interval);
        Assert.True(await passed.WaitAsync(s_patience).ConfigureAwait(true));
        Assert.False(healthy.IsCompleted);

        await stop.CancelAsync().ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<InvalidOperationException>(workers.WhenAllAsync).ConfigureAwait(true);
        _ = Assert.Single(_log.Entries);
    }

    [Theory]
    [InlineData(false, "Background worker ended before the host stopped Worker=relay.")]
    [InlineData(true, "Background worker failed Worker=relay ExceptionType=TaskCanceledException.")]
    public async Task Worker_EndingBeforeTheStop_IsTold(bool cancelled, string expected)
    {
        using CancellationTokenSource stop = new();
        TaskCompletionSource ending = new();
        using HostWorkers workers = new(null, _log, stop.Token, ("relay", ending.Task));
        Assert.Empty(_log.Entries);

        if (cancelled)
        {
            ending.SetCanceled(CancellationToken.None);
        }
        else
        {
            ending.SetResult();
        }

        Assert.True(await _log.Written.WaitAsync(s_patience).ConfigureAwait(true));
        Assert.Contains(expected, Assert.Single(_log.Entries), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stop_AndSwitchedOffWorker_LogNothing()
    {
        using CancellationTokenSource stop = new();
        Task returning = OrganizationLoop.RunAsync(_time, OrganizationLoop.Interval, static _ => Task.CompletedTask, stop.Token);
        Task cancelled = Task.Delay(Timeout.Infinite, stop.Token);
        using HostWorkers workers = new(null, _log, stop.Token, ("reminder", returning), ("retention", null), ("inbound", cancelled));

        await stop.CancelAsync().ConfigureAwait(true);
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(workers.WhenAllAsync).ConfigureAwait(true);

        Assert.Empty(_log.Entries);
    }

    private sealed class SignalLogger : ILogger, IDisposable
    {
        public ConcurrentQueue<string> Entries { get; } = new();

        public SemaphoreSlim Written { get; } = new(0);

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            this.Entries.Enqueue("[" + logLevel + "] " + formatter(state, exception) + exception);
            _ = this.Written.Release();
        }

        public void Dispose() => this.Written.Dispose();
    }
}
