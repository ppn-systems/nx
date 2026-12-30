// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Handlers.Realtime;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class RoomSerialDispatcherRetireTests
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(10);

    private static readonly OrganizationId s_organization = RealtimeIds.NewOrganization();
    private static readonly RoomId s_room = RoomId.NewVersion7();

    private static bool Enqueue(RoomSerialDispatcher d, long seq, out Task completion)
        => d.TryEnqueue(s_organization, RealtimeHelpers.Message(s_organization, s_room, seq), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None, out completion);

    [Fact]
    public async Task TryEnqueue_FromInsideTheRetireCallback_ReturnsFalse_AndQueuesNothing()
    {
        int ran = 0;
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim hold = new(false);
        RoomSerialDispatcher d = new(
            item =>
            {
                _ = Interlocked.Increment(ref ran);
                return Task.CompletedTask;
            },
            retired =>
            {
                _ = entered.TrySetResult();
                _ = hold.Wait(s_bound);
            });

        Assert.True(Enqueue(d, 1, out Task first));
        await entered.Task.WaitAsync(s_bound);

        bool accepted = Enqueue(d, 2, out Task completion);

        Assert.False(accepted);
        Assert.True(completion.IsCompletedSuccessfully);
        hold.Set();
        await first.WaitAsync(s_bound);
        Assert.Equal(1, Volatile.Read(ref ran));
    }

    [Fact]
    public async Task TryEnqueue_WhileTheWorkerIsRunning_QueuesBehindIt_AndTheDispatcherRetiresOnceAfterTheLastItem()
    {
        int retired = 0;
        ConcurrentQueue<long> seen = new();
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource firstStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RoomSerialDispatcher d = new(
            async item =>
            {
                seen.Enqueue(item.Message.RoomSeq);
                if (item.Message.RoomSeq == 1)
                {
                    _ = firstStarted.TrySetResult();
                    await gate.Task.ConfigureAwait(false);
                }
            },
            retiredDispatcher => Interlocked.Increment(ref retired));

        Assert.True(Enqueue(d, 1, out Task first));
        await firstStarted.Task.WaitAsync(s_bound);
        Assert.True(Enqueue(d, 2, out Task second));
        Assert.True(Enqueue(d, 3, out Task third));
        Assert.Equal(0, Volatile.Read(ref retired));

        int retiredAtLastCompletion = -1;
        Task observed = third.ContinueWith(
            _ => retiredAtLastCompletion = Volatile.Read(ref retired),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        gate.SetResult();
        await Task.WhenAll(first, second, third, observed).WaitAsync(s_bound);

        Assert.Equal([1L, 2L, 3L], [.. seen]);
        Assert.Equal(1, retiredAtLastCompletion);
        Assert.Equal(1, Volatile.Read(ref retired));
    }

    [Fact]
    public async Task Retire_CompletionOfTheLastItem_IsObservableOnlyAfterTheRegistryRemoval()
    {
        bool removed = false;
        RoomSerialDispatcher d = new(_ => Task.CompletedTask, retired => Volatile.Write(ref removed, true));

        Assert.True(Enqueue(d, 1, out Task completion));
        await completion.WaitAsync(s_bound);

        Assert.True(Volatile.Read(ref removed));
    }
}

// TEMPORARY (#966): says, when a queued work item waits long for a pool thread, what the pool and the process look like.
internal static class PoolProbe
{
#pragma warning disable CA2255
    [System.Runtime.CompilerServices.ModuleInitializer]
#pragma warning restore CA2255
    internal static void Start() => new Thread(Watch) { IsBackground = true }.Start();

    private static void Watch()
    {
        string? report = Environment.GetEnvironmentVariable("NX_TEST_REPORT_FILE");
        if (string.IsNullOrEmpty(report))
        {
            return;
        }

        System.Diagnostics.Process process = System.Diagnostics.Process.GetCurrentProcess();
        double worst = 0;
        int lines = 0;
        while (true)
        {
            ManualResetEventSlim ran = new();
            long queued = System.Diagnostics.Stopwatch.GetTimestamp();
            TimeSpan cpu = process.TotalProcessorTime;
            _ = ThreadPool.UnsafeQueueUserWorkItem(static state => ((ManualResetEventSlim)state!).Set(), ran);
            string? slow = null;
            if (!ran.Wait(1000))
            {
                slow = $"threads={ThreadPool.ThreadCount} pending={ThreadPool.PendingWorkItemCount}";
                ran.Wait();
            }

            double waited = System.Diagnostics.Stopwatch.GetElapsedTime(queued).TotalSeconds;
            long sleeping = System.Diagnostics.Stopwatch.GetTimestamp();
            Thread.Sleep(100);
            double slept = System.Diagnostics.Stopwatch.GetElapsedTime(sleeping).TotalSeconds;
            if (slow is not null && (waited > worst || lines < 15))
            {
                worst = Math.Max(worst, waited);
                lines++;
                process.Refresh();
                double cores = (process.TotalProcessorTime - cpu).TotalSeconds / waited;
                System.IO.File.AppendAllText(report, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"[nx-pool] waited {waited:F1} s for a pool thread; after 1 s: {slow}; processors={Environment.ProcessorCount}; this process used {cores:F1} cores meanwhile; a 100 ms sleep took {slept * 1000:F0} ms\n"));
            }
        }
    }
}
