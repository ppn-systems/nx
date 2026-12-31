// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Contracts.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Handlers.Realtime;
using Xunit;

namespace Nx.Host.Tests.Realtime.Rooms;

public sealed class RoomDispatcherRegistryTests
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(10);

    private static readonly OrganizationId s_organization = RealtimeIds.NewOrganization();
    private static readonly RoomId s_room = RoomId.NewVersion7();

    [Fact]
    public async Task Enqueue_WhenTheRoomsDispatcherRetiredButIsStillRegistered_RunsOnAFreshDispatcher()
    {
        using Fixture f = new();
        RoomDispatcherRegistry registry = f.NewRegistry();

        Task first = registry.EnqueueAsync(s_organization, RealtimeHelpers.Message(s_organization, s_room, 1), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None);
        await f.Entered.Task.WaitAsync(s_bound);
        Assert.Equal(1, registry.ActiveCount);

        Task second = registry.EnqueueAsync(s_organization, RealtimeHelpers.Message(s_organization, s_room, 2), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None);

        Assert.False(second.IsCanceled);
        Assert.False(first.IsCompleted);
        f.SuccessorGate.SetResult();
        f.Hold.Set();
        await Task.WhenAll(first, second).WaitAsync(s_bound);

        Assert.Equal([1L, 2L], [.. f.Seen]);
        Assert.Equal(2, f.Created);
        Assert.Equal(0, registry.ActiveCount);
    }

    [Fact]
    public async Task LateRetireCallbackOfTheOldDispatcher_NeverEvictsItsSuccessor()
    {
        using Fixture f = new();
        RoomDispatcherRegistry registry = f.NewRegistry();

        Task first = registry.EnqueueAsync(s_organization, RealtimeHelpers.Message(s_organization, s_room, 1), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None);
        await f.Entered.Task.WaitAsync(s_bound);
        Task second = registry.EnqueueAsync(s_organization, RealtimeHelpers.Message(s_organization, s_room, 2), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None);

        f.Hold.Set();
        await first.WaitAsync(s_bound);
        Assert.Equal(1, registry.ActiveCount);

        f.SuccessorGate.SetResult();
        await second.WaitAsync(s_bound);
        await WaitUntilEmptyAsync(registry);
        Assert.Equal(0, registry.ActiveCount);
    }

    private static async Task WaitUntilEmptyAsync(RoomDispatcherRegistry registry)
        => await registry.DisposeAsync().AsTask().WaitAsync(s_bound).ConfigureAwait(true);

    private sealed class Fixture : IDisposable
    {
        private int _created;

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource SuccessorGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ManualResetEventSlim Hold { get; } = new(false);

        public ConcurrentQueue<long> Seen { get; } = new();

        public int Created => Volatile.Read(ref _created);

        public RoomDispatcherRegistry NewRegistry()
            => new(
                async item =>
                {
                    this.Seen.Enqueue(item.Message.RoomSeq);
                    if (item.Message.RoomSeq != 1)
                    {
                        await this.SuccessorGate.Task.ConfigureAwait(false);
                    }
                },
                (worker, onRetired) =>
                {
                    bool isFirst = Interlocked.Increment(ref _created) == 1;
                    return new RoomSerialDispatcher(worker, retired =>
                    {
                        if (isFirst)
                        {
                            _ = this.Entered.TrySetResult();
                            _ = this.Hold.Wait(s_bound);
                        }

                        onRetired(retired);
                    });
                });

        public void Dispose() => this.Hold.Dispose();
    }
}
