// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Contracts.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Handlers.Realtime;
using Xunit;

namespace Nx.Host.Tests.Realtime.Rooms;

public sealed class RoomSerialDispatcherTests
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(10);

    private static readonly OrganizationId s_organization = RealtimeIds.NewOrganization();
    private static readonly RoomId s_room = RoomId.NewVersion7();

    private static bool Enqueue(RoomSerialDispatcher d, long seq, out Task completion)
        => d.TryEnqueue(s_organization, RealtimeHelpers.Message(s_organization, s_room, seq), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None, out completion);

    [Fact]
    public async Task Worker_ThrowsForOneItem_FaultsThatCompletionOnly_AndLaterItemsStillRun()
    {
        int retired = 0;
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RoomSerialDispatcher d = new(
            async item =>
            {
                await gate.Task.ConfigureAwait(false);
                if (item.Message.RoomSeq == 1)
                {
                    throw new InvalidOperationException("boom");
                }
            },
            retiredDispatcher => Interlocked.Increment(ref retired));

        Assert.True(Enqueue(d, 1, out Task first));
        Assert.True(Enqueue(d, 2, out Task second));
        gate.SetResult();

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => first.WaitAsync(s_bound));
        await second.WaitAsync(s_bound);
        await d.WhenIdleAsync().WaitAsync(s_bound);
        Assert.Equal(1, Volatile.Read(ref retired));
    }

    [Fact]
    public async Task Worker_ThrowsOutOfMemory_FaultsInFlightAndQueuedItems_AndRetires()
    {
        int retired = 0;
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RoomSerialDispatcher d = new(
            async item =>
            {
                await gate.Task.ConfigureAwait(false);
#pragma warning disable CA2201 // Simulates the runtime-raised exception on purpose.
                throw new OutOfMemoryException();
#pragma warning restore CA2201
            },
            retiredDispatcher => Interlocked.Increment(ref retired));

        Assert.True(Enqueue(d, 1, out Task first));
        Assert.True(Enqueue(d, 2, out Task second));
        Assert.True(Enqueue(d, 3, out Task third));
        gate.SetResult();

        foreach (Task t in new[] { first, second, third })
        {
            Exception ex = await Assert.ThrowsAnyAsync<Exception>(() => t.WaitAsync(s_bound));
            Assert.IsNotType<TimeoutException>(ex);
            Assert.True(t.IsCanceled || t.IsFaulted);
        }

        await d.WhenIdleAsync().WaitAsync(s_bound);
        Assert.Equal(1, Volatile.Read(ref retired));
        Assert.False(Enqueue(d, 4, out _));
    }

    [Fact]
    public async Task TryEnqueue_AfterRetire_ReturnsFalse_AndEnqueuesNothing()
    {
        int ran = 0;
        RoomSerialDispatcher d = new(item =>
        {
            _ = Interlocked.Increment(ref ran);
            return Task.CompletedTask;
        }, retiredDispatcher => { });

        Assert.True(Enqueue(d, 1, out Task first));
        await first.WaitAsync(s_bound);
        await d.WhenIdleAsync().WaitAsync(s_bound);

        Assert.False(Enqueue(d, 2, out Task rejected));
        Assert.True(rejected.IsCompletedSuccessfully);
        Assert.Equal(1, Volatile.Read(ref ran));
    }

    [Fact]
    public async Task Worker_NeverRunsTwoItemsConcurrently()
    {
        int inFlight = 0;
        int max = 0;
        long processed = 0;
        RoomSerialDispatcher d = new(
            async item =>
            {
                int now = Interlocked.Increment(ref inFlight);
                int seen;
                while (now > (seen = Volatile.Read(ref max)) && Interlocked.CompareExchange(ref max, now, seen) != seen)
                {
                }

                await Task.Yield();
                _ = Interlocked.Increment(ref processed);
                _ = Interlocked.Decrement(ref inFlight);
            },
            retiredDispatcher => { });

        List<Task> all = [];
        Task[] producers = [.. Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            for (int i = 0; i < 50; i++)
            {
                if (Enqueue(d, i, out Task c))
                {
                    lock (all)
                    {
                        all.Add(c);
                    }
                }
            }
        }))];
        await Task.WhenAll(producers).WaitAsync(s_bound);
        Task[] snapshot;
        lock (all)
        {
            snapshot = [.. all];
        }

        await Task.WhenAll(snapshot).WaitAsync(s_bound);
        Assert.Equal(1, Volatile.Read(ref max));
        Assert.Equal(snapshot.Length, (int)Volatile.Read(ref processed));
    }
}
