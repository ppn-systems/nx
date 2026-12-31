// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Nx.Handlers.Session;
using Xunit;

namespace Nx.Host.Tests.Sessions;

public sealed partial class ResumeAdmissionGateTests
{
    private static readonly TimeSpan s_hangGuard = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(2);

    [Fact]
    public async Task TryEnter_UpToMaxConcurrent_AdmitsImmediately_AndTheNextCallerIsQueuedUntilRelease()
    {
        FakeTimeProvider time = new();
        ResumeAdmissionGate gate = new(2, s_wait, time);

        ValueTask<bool> first = gate.TryEnterAsync(CancellationToken.None);
        ValueTask<bool> second = gate.TryEnterAsync(CancellationToken.None);
        Assert.True(first.IsCompletedSuccessfully);
        Assert.True(second.IsCompletedSuccessfully);
        Assert.True(await first.ConfigureAwait(true));
        Assert.True(await second.ConfigureAwait(true));
        Assert.Equal(0, gate.Available);

        Task<bool> third = gate.TryEnterAsync(CancellationToken.None).AsTask();
        Assert.False(third.IsCompleted);

        gate.Release();
        Assert.True(await third.WaitAsync(s_hangGuard).ConfigureAwait(true));
        Assert.Equal(0, gate.Available);
    }

    [Fact]
    public async Task TryEnter_QueueWaitExpires_ReturnsFalse_AndDoesNotConsumeASlot()
    {
        FakeTimeProvider time = new();
        ResumeAdmissionGate gate = new(1, s_wait, time);

        Assert.True(await gate.TryEnterAsync(CancellationToken.None).ConfigureAwait(true));
        Task<bool> second = gate.TryEnterAsync(CancellationToken.None).AsTask();
        Assert.False(second.IsCompleted);

        time.Advance(s_wait);
        Assert.False(await second.WaitAsync(s_hangGuard).ConfigureAwait(true));

        gate.Release();
        Assert.Equal(1, gate.Available);
        Assert.True(await gate.TryEnterAsync(CancellationToken.None).ConfigureAwait(true));
    }

    [Fact]
    public async Task TryEnter_JustBeforeTheWaitExpires_IsStillQueued()
    {
        FakeTimeProvider time = new();
        ResumeAdmissionGate gate = new(1, s_wait, time);

        Assert.True(await gate.TryEnterAsync(CancellationToken.None).ConfigureAwait(true));
        Task<bool> waiter = gate.TryEnterAsync(CancellationToken.None).AsTask();

        time.Advance(TimeSpan.FromMilliseconds(1999));
        Assert.False(waiter.IsCompleted);

        gate.Release();
        Assert.True(await waiter.WaitAsync(s_hangGuard).ConfigureAwait(true));
    }

    [Fact]
    public async Task TryEnter_ZeroWait_RejectsImmediatelyWithoutATimer()
    {
        FakeTimeProvider time = new();
        ResumeAdmissionGate gate = new(1, TimeSpan.Zero, time);

        Assert.True(await gate.TryEnterAsync(CancellationToken.None).ConfigureAwait(true));
        ValueTask<bool> second = gate.TryEnterAsync(CancellationToken.None);
        Assert.True(second.IsCompletedSuccessfully);
        Assert.False(await second.ConfigureAwait(true));
    }

    [Fact]
    public async Task TryEnter_CallerCancellation_Throws_AndIsNotReportedAsBusy()
    {
        FakeTimeProvider time = new();
        ResumeAdmissionGate gate = new(1, s_wait, time);
        Assert.True(await gate.TryEnterAsync(CancellationToken.None).ConfigureAwait(true));

        using CancellationTokenSource cts = new();
        Task<bool> waiter = gate.TryEnterAsync(cts.Token).AsTask();
        Assert.False(waiter.IsCompleted);

        await cts.CancelAsync().ConfigureAwait(true);
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter.WaitAsync(s_hangGuard)).ConfigureAwait(true);

        gate.Release();
        Assert.Equal(1, gate.Available);
    }

    [Fact]
    public void Constructor_RejectsInvalidArguments()
    {
        FakeTimeProvider time = new();
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new ResumeAdmissionGate(0, s_wait, time));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new ResumeAdmissionGate(1, TimeSpan.FromSeconds(-1), time));
        _ = Assert.Throws<ArgumentNullException>(() => new ResumeAdmissionGate(1, s_wait, null!));
    }

    [Fact]
    public async Task ManyWaiters_AreAdmittedOneForOneAsSlotsFree_AndNeverExceedMax()
    {
        const int Max = 4;
        const int Entrants = 20;
        FakeTimeProvider time = new();
        ResumeAdmissionGate gate = new(Max, s_wait, time);

        int inFlight = 0;
        int maxInFlight = 0;
        TaskCompletionSource saturated = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource[] release = new TaskCompletionSource[Entrants];
        for (int i = 0; i < Entrants; i++)
        {
            release[i] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        Task<bool>[] entrants = new Task<bool>[Entrants];
        for (int i = 0; i < Entrants; i++)
        {
            int index = i;
            entrants[i] = Task.Run(async () =>
            {
                if (!await gate.TryEnterAsync(CancellationToken.None).ConfigureAwait(false))
                {
                    return false;
                }

                try
                {
                    int now = Interlocked.Increment(ref inFlight);
                    int seen;
                    do
                    {
                        seen = Volatile.Read(ref maxInFlight);
                    }
                    while (now > seen && Interlocked.CompareExchange(ref maxInFlight, now, seen) != seen);

                    if (now == Max)
                    {
                        _ = saturated.TrySetResult();
                    }

                    await release[index].Task.ConfigureAwait(false);
                    return true;
                }
                finally
                {
                    _ = Interlocked.Decrement(ref inFlight);
                    gate.Release();
                }
            });
        }

        // Wait until the gate is saturated (4 in flight, 16 queued), then complete in index order: each
        // completion frees one slot for the next queued waiter.
        await saturated.Task.WaitAsync(s_hangGuard).ConfigureAwait(true);
        for (int i = 0; i < Entrants; i++)
        {
            release[i].SetResult();
        }

        bool[] results = await Task.WhenAll(entrants).WaitAsync(s_hangGuard).ConfigureAwait(true);
        Assert.All(results, Assert.True);
        Assert.Equal(Max, Volatile.Read(ref maxInFlight));
        Assert.Equal(Max, gate.Available);
    }

    [Fact]
    public async Task Counters_TrackAdmittedDeniedAndPeak()
    {
        FakeTimeProvider time = new();
        ResumeAdmissionGate gate = new(2, TimeSpan.Zero, time);

        Assert.True(await gate.TryEnterAsync(CancellationToken.None).ConfigureAwait(true));
        Assert.True(await gate.TryEnterAsync(CancellationToken.None).ConfigureAwait(true));
        Assert.False(await gate.TryEnterAsync(CancellationToken.None).ConfigureAwait(true));

        Assert.Equal(2, gate.Admitted);
        Assert.Equal(1, gate.Denied);
        Assert.Equal(2, gate.PeakInFlight);

        gate.Release();
        gate.Release();
        Assert.Equal(2, gate.PeakInFlight);
    }

    [Fact]
    public async Task DenialLog_IsTimeGated_AndCarriesNoIdentifiers()
    {
        FakeTimeProvider time = new();
        CapturingLogger logger = new();
        ResumeAdmissionGate gate = new(1, TimeSpan.Zero, time, logger);
        Assert.True(await gate.TryEnterAsync(CancellationToken.None).ConfigureAwait(true));

        for (int i = 0; i < 5; i++)
        {
            Assert.False(await gate.TryEnterAsync(CancellationToken.None).ConfigureAwait(true));
        }

        _ = Assert.Single(logger.Entries);
        Assert.Equal(1202, logger.Entries[0].Id);

        time.Advance(TimeSpan.FromSeconds(10));
        Assert.False(await gate.TryEnterAsync(CancellationToken.None).ConfigureAwait(true));

        Assert.Equal(2, logger.Entries.Count);
        Assert.Contains("SuppressedSinceLast=4", logger.Entries[1].Message, StringComparison.Ordinal);
        foreach ((int _, string message) in logger.Entries)
        {
            Assert.DoesNotMatch(GuidPattern(), message);
            Assert.DoesNotContain("nxs_", message, StringComparison.Ordinal);
            Assert.DoesNotMatch(IpPattern(), message);
        }
    }

    [GeneratedRegex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex GuidPattern();

    [GeneratedRegex(@"\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}")]
    private static partial Regex IpPattern();

    private sealed class CapturingLogger : ILogger
    {
        public List<(int Id, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Entries.Add((eventId.Id, formatter(state, exception)));
    }
}
