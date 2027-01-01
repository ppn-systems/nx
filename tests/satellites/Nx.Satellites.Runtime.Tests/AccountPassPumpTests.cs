// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Satellites.TestDoubles;
using Xunit;

namespace Nx.Satellites.Runtime.Tests;

public sealed class AccountPassPumpTests
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(10);
    private static readonly OrganizationId s_organization = OrganizationId.NewVersion7();

    [Fact]
    public async Task Signal_Burst_RunsOnePassAtATimeAndOneFollowUp()
    {
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int passes = 0;
        int concurrent = 0;
        int maxConcurrent = 0;
        AccountPassPump pump = new(
            async (_, _, _) =>
            {
                int now = Interlocked.Increment(ref concurrent);
                maxConcurrent = Math.Max(maxConcurrent, now);
                if (Interlocked.Increment(ref passes) == 1)
                {
                    entered.SetResult();
                    await release.Task.ConfigureAwait(false);
                }

                _ = Interlocked.Decrement(ref concurrent);
            },
            static (_, _) => { });
        Guid account = Guid.CreateVersion7();

        pump.Signal(s_organization, account, CancellationToken.None);
        await entered.Task.WaitAsync(s_wait).ConfigureAwait(true);
        for (int i = 0; i < 50; i++)
        {
            pump.Signal(s_organization, account, CancellationToken.None);
        }

        release.SetResult();
        await pump.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Equal(2, Volatile.Read(ref passes));
        Assert.Equal(1, maxConcurrent);
    }

    [Fact]
    public async Task Signal_PassThrows_CallsOnFaultAndKeepsPumping()
    {
        List<(Guid Account, Exception Error)> faults = [];
        int passes = 0;
        AccountPassPump pump = new(
            (_, _, _) => Interlocked.Increment(ref passes) == 1 ? throw new InvalidOperationException("boom") : Task.CompletedTask,
            (account, ex) => faults.Add((account, ex)));
        Guid id = Guid.CreateVersion7();

        pump.Signal(s_organization, id, CancellationToken.None);
        await pump.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);
        pump.Signal(s_organization, id, CancellationToken.None);
        await pump.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

        (Guid account, Exception error) = Assert.Single(faults);
        Assert.Equal(id, account);
        _ = Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(2, passes);
    }

    [Fact]
    public async Task Signal_ShutdownCancelled_DoesNotCallOnFault()
    {
        using CancellationTokenSource shutdown = new();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int faults = 0;
        AccountPassPump pump = new(
            async (_, _, ct) =>
            {
                entered.SetResult();
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            },
            (_, _) => Interlocked.Increment(ref faults));

        pump.Signal(s_organization, Guid.CreateVersion7(), shutdown.Token);
        await entered.Task.WaitAsync(s_wait).ConfigureAwait(true);
        await shutdown.CancelAsync().ConfigureAwait(true);
        await pump.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Equal(0, faults);
    }

    [Fact]
    public async Task Outbound_PassThrows_LogsTheAccountAndTheErrorTypeOnly()
    {
        CapturingLogger logger = new();
        AccountPassPump pump = AccountPassPump.Outbound(static (_, _, _) => throw new InvalidOperationException("provider text"), logger);
        Guid account = Guid.CreateVersion7();

        pump.Signal(s_organization, account, CancellationToken.None);
        await pump.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Equal($"Outbound delivery pass for account {account} failed (InvalidOperationException); later signals still run.", Assert.Single(logger.Lines));
    }

    [Fact]
    public async Task WhenIdleAsync_CompletesAfterLastPass()
    {
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        AccountPassPump pump = new((_, _, _) => release.Task, static (_, _) => { });

        pump.Signal(s_organization, Guid.CreateVersion7(), CancellationToken.None);
        Task idle = pump.WhenIdleAsync();
        Assert.False(idle.IsCompleted);

        release.SetResult();
        await idle.WaitAsync(s_wait).ConfigureAwait(true);
        await pump.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);
    }
}
