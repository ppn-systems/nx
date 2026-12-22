// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Nx.Satellites.Runtime.Tests;

public sealed class PeriodicSweepTests
{
    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task RunAsync_SweepThrows_ReportsAndContinues()
    {
        FakeTimeProvider time = new();
        using CancellationTokenSource cts = new();
        List<Exception> failures = [];
        using SemaphoreSlim sweeps = new(0);
        int calls = 0;
        Task run = PeriodicSweep.RunAsync(
            s_interval,
            time,
            ct =>
            {
                ct.ThrowIfCancellationRequested();
                _ = sweeps.Release();
                return Interlocked.Increment(ref calls) == 1 ? throw new InvalidOperationException("boom") : Task.CompletedTask;
            },
            failures.Add,
            cts.Token);

        time.Advance(s_interval);
        Assert.True(await sweeps.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true));
        time.Advance(s_interval);
        Assert.True(await sweeps.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true));

        await cts.CancelAsync().ConfigureAwait(true);
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run).ConfigureAwait(true);
        _ = Assert.IsType<InvalidOperationException>(Assert.Single(failures));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task RunAsync_Cancelled_Throws()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => PeriodicSweep.RunAsync(s_interval, new FakeTimeProvider(), static _ => Task.CompletedTask, static _ => { }, cts.Token)).ConfigureAwait(true);
    }
}
