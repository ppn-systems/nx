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
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(60);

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

// TEMPORARY (#966): every two seconds, how busy the machine and the pool are and how long one password hash takes.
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
        System.Diagnostics.Stopwatch since = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            process.Refresh();
            TimeSpan cpu = process.TotalProcessorTime;
            System.Diagnostics.Stopwatch window = System.Diagnostics.Stopwatch.StartNew();
            Thread.Sleep(1000);
            System.Diagnostics.Stopwatch hash = System.Diagnostics.Stopwatch.StartNew();
            _ = Nalix.Codec.Security.Hashing.Pbkdf2.Encoded.Hash("probe-password");
            double hashed = hash.Elapsed.TotalMilliseconds;
            ManualResetEventSlim ran = new();
            System.Diagnostics.Stopwatch queued = System.Diagnostics.Stopwatch.StartNew();
            _ = ThreadPool.UnsafeQueueUserWorkItem(static state => ((ManualResetEventSlim)state!).Set(), ran);
            _ = ran.Wait(1000);
            double waited = queued.Elapsed.TotalMilliseconds;
            process.Refresh();
            double cores = (process.TotalProcessorTime - cpu).TotalSeconds / window.Elapsed.TotalSeconds;
            string load = System.IO.File.Exists("/proc/loadavg") ? System.IO.File.ReadAllText("/proc/loadavg").Split(' ')[0] : "?";
            System.IO.File.AppendAllText(report, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"[nx-pool] t={since.Elapsed.TotalSeconds:F0}s load={load} cores={cores:F1} threads={ThreadPool.ThreadCount} pending={ThreadPool.PendingWorkItemCount} hash={hashed:F0}ms queue={waited:F0}ms\n"));
        }
    }
}

