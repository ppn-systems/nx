// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Network.Connections;
using NSubstitute;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Domain.Identifiers;
using Nx.Handlers.Realtime;
using Nx.Handlers.Realtime.Notifiers;
using Xunit;

namespace Nx.Host.Tests.Realtime.Rooms;

public sealed class RoomTimelineDispatchTests
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(10);

    private readonly RealtimeTestKit _kit = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _gates = new();

    private RoomTimelineDispatch Create() => new(_kit.Hub, _kit.Broadcaster, _kit.Groups, _kit.Registry);

    private RoomTimelineDispatch Create(IConnectionBroadcaster broadcaster) => new(_kit.Hub, broadcaster, _kit.Groups, _kit.Registry);

    private ChatRealtimeNotifier Notifier() => new(_kit.Hub, _kit.Broadcaster, _kit.Groups, _kit.Registry);

    private static long[] Seqs(TestConnection c) => [.. c.Received.Select(p => RoomTimelineEvent.Deserialize(p.Bytes).Message.RoomSeq)];

    private void Gate(OrganizationId organization, RoomId room)
    {
        _gates[RealtimeIds.Room(organization, room)] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _kit.Broadcaster.BeforeMulticast = group => _gates.TryGetValue(group, out TaskCompletionSource? g) ? g.Task : Task.CompletedTask;
    }

    private void Release(OrganizationId organization, RoomId room) => _gates[RealtimeIds.Room(organization, room)].SetResult();

    private async Task<TestConnection> JoinAsync(OrganizationId organization, RoomId room)
    {
        TestConnection reader = _kit.Connect(organization, RealtimeIds.NewMember());
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Room(organization, room), reader.Connection, CancellationToken.None).ConfigureAwait(false);
        return reader;
    }

    [Fact]
    public async Task Change_HiddenFromAMember_ReachesEveryOtherConnectionOnceAndInOrder_AndNoneOfThatMember()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId room = RoomId.NewVersion7();
        MemberId hidden = RealtimeIds.NewMember();
        MemberId other = RealtimeIds.NewMember();
        TestConnection[] hiddenDevices = [_kit.Connect(organization, hidden), _kit.Connect(organization, hidden)];
        TestConnection[] otherDevices = [_kit.Connect(organization, other), _kit.Connect(organization, other), _kit.Connect(organization, RealtimeIds.NewMember())];
        foreach (TestConnection device in hiddenDevices.Concat(otherDevices))
        {
            await _kit.Groups.AddToGroupAsync(RealtimeIds.Room(organization, room), device.Connection, CancellationToken.None).ConfigureAwait(true);
        }

        await using ChatRealtimeNotifier notifier = this.Notifier();

        Task change = notifier.PublishRoomMessageChangedAsync(organization, RealtimeHelpers.Message(organization, room, 1), new MessageHiddenMembers([hidden]), RoomTimelineEventKind.MessageEdited);
        Task created = notifier.PublishRoomMessageCreatedAsync(organization, RealtimeHelpers.Message(organization, room, 2));
        Task later = notifier.PublishRoomMessageChangedAsync(organization, RealtimeHelpers.Message(organization, room, 3), new MessageHiddenMembers([hidden]), RoomTimelineEventKind.MessageReactionsChanged);
        await Task.WhenAll(change, created, later).WaitAsync(s_bound);

        // The new message is the positive control: the hidden member's connections are in the room and do receive.
        Assert.All(hiddenDevices, device => Assert.Equal([2L], Seqs(device)));
        Assert.All(otherDevices, device => Assert.Equal([1L, 2L, 3L], Seqs(device)));
    }

    [Fact]
    public async Task Change_HiddenFromAMember_StillSkipsTheExcludedConnection()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId room = RoomId.NewVersion7();
        MemberId hidden = RealtimeIds.NewMember();
        TestConnection actor = _kit.Connect(organization, RealtimeIds.NewMember());
        TestConnection peer = _kit.Connect(organization, RealtimeIds.NewMember());
        TestConnection left = _kit.Connect(organization, hidden);
        foreach (TestConnection device in new[] { actor, peer, left })
        {
            await _kit.Groups.AddToGroupAsync(RealtimeIds.Room(organization, room), device.Connection, CancellationToken.None).ConfigureAwait(true);
        }

        await using RoomTimelineDispatch dispatch = this.Create();

        await dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, room, 1), new MessageHiddenMembers([hidden]), RoomTimelineEventKind.MessageEdited, actor.Id, CancellationToken.None).WaitAsync(s_bound);

        Assert.Empty(actor.Received);
        Assert.Empty(left.Received);
        Assert.Equal([1L], Seqs(peer));
        Assert.False(Assert.Single(_kit.Broadcaster.Multicasts).Except);
    }

    [Fact]
    public async Task Change_HiddenFromAMember_IsNotSentToAConnectionWhoseMemberIsNoLongerKnown()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId room = RoomId.NewVersion7();
        MemberId hidden = RealtimeIds.NewMember();
        TestConnection signedOut = _kit.Connect(organization, hidden);
        TestConnection peer = _kit.Connect(organization, RealtimeIds.NewMember());
        foreach (TestConnection device in new[] { signedOut, peer })
        {
            await _kit.Groups.AddToGroupAsync(RealtimeIds.Room(organization, room), device.Connection, CancellationToken.None).ConfigureAwait(true);
        }

        // The state between a revocation and its disconnect: still in the room group, no longer in any member's list.
        _kit.Registry.ClearPrincipal(signedOut.Id);
        await using RoomTimelineDispatch dispatch = this.Create();

        await dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, room, 1), new MessageHiddenMembers([hidden]), RoomTimelineEventKind.MessageEdited, null, CancellationToken.None).WaitAsync(s_bound);

        Assert.Empty(signedOut.Received);
        Assert.Equal([1L], Seqs(peer));
    }

    [Fact]
    public async Task Change_HiddenFromAMember_ReachesTheOthersWhileOneSendNeverCompletes()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId room = RoomId.NewVersion7();
        TestConnection stalled = _kit.Connect(organization, RealtimeIds.NewMember());
        TestConnection[] healthy = [.. Enumerable.Range(0, 5).Select(_ => _kit.Connect(organization, RealtimeIds.NewMember()))];
        foreach (TestConnection device in healthy.Prepend(stalled))
        {
            await _kit.Groups.AddToGroupAsync(RealtimeIds.Room(organization, room), device.Connection, CancellationToken.None).ConfigureAwait(true);
        }

        TaskCompletionSource<IAsyncDisposable> sendLock = new(TaskCreationOptions.RunContinuationsAsynchronously);
#pragma warning disable CA2012 // NSubstitute set-up of a ValueTask member.
        _ = stalled.Connection.Transport.AcquireSendLockAsync(default).ReturnsForAnyArgs(new ValueTask<IAsyncDisposable>(sendLock.Task));
#pragma warning restore CA2012

        // The hub of the server does the sending here: the kit's broadcaster does not send through the connections.
        using ConnectionHub hub = new();
        await using RoomTimelineDispatch dispatch = this.Create(hub);

        Task change = dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, room, 1), new MessageHiddenMembers([RealtimeIds.NewMember()]), RoomTimelineEventKind.MessageEdited, null, CancellationToken.None);
        try
        {
            using CancellationTokenSource bound = new(s_bound);
            while (healthy.Any(device => device.Received.Count == 0))
            {
                bound.Token.ThrowIfCancellationRequested();
                await Task.Yield();
            }

            Assert.False(change.IsCompleted);
            Assert.All(healthy, device => Assert.Equal([1L], Seqs(device)));
        }
        finally
        {
            sendLock.SetResult(Substitute.For<IAsyncDisposable>());
        }

        await change.WaitAsync(s_bound);
    }

    [Fact]
    public async Task SameRoom_GatedFirstItem_DeliversAllItemsInEnqueueOrder()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId room = RoomId.NewVersion7();
        TestConnection reader = await this.JoinAsync(organization, room);
        await using RoomTimelineDispatch dispatch = this.Create();
        this.Gate(organization, room);

        // The last pair is out of sequence: delivery follows the enqueue order, never RoomSeq, and clients must tolerate that.
        long[] seqs = [.. Enumerable.Range(1, 50).Select(i => (long)i), 52, 51];
        List<Task> pending = [];
        foreach (long seq in seqs)
        {
            pending.Add(dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, room, seq), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None));
        }

        Assert.Empty(reader.Received);
        this.Release(organization, room);
        await Task.WhenAll(pending).WaitAsync(s_bound);

        Assert.Equal(seqs, Seqs(reader));
    }

    [Fact]
    public async Task SameRoom_ConcurrentProducersForDifferentRooms_EachRoomInOrder()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId[] rooms = [.. Enumerable.Range(0, 8).Select(_ => RoomId.NewVersion7())];
        TestConnection[] readers = new TestConnection[rooms.Length];
        for (int i = 0; i < rooms.Length; i++)
        {
            readers[i] = await this.JoinAsync(organization, rooms[i]);
        }

        await using RoomTimelineDispatch dispatch = this.Create();
        Task[] producers = [.. rooms.Select(room => Task.Run(async () =>
        {
            List<Task> pending = [];
            for (int seq = 1; seq <= 100; seq++)
            {
                pending.Add(dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, room, seq), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None));
            }

            await Task.WhenAll(pending).ConfigureAwait(false);
        }))];

        await Task.WhenAll(producers).WaitAsync(s_bound);

        foreach (TestConnection reader in readers)
        {
            Assert.Equal(Enumerable.Range(1, 100).Select(i => (long)i), Seqs(reader));
        }
    }

    [Fact]
    public async Task SlowRoom_DoesNotBlockAnotherRoom()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId roomA = RoomId.NewVersion7();
        RoomId roomB = RoomId.NewVersion7();
        TestConnection readerA = await this.JoinAsync(organization, roomA);
        TestConnection readerB = await this.JoinAsync(organization, roomB);
        await using RoomTimelineDispatch dispatch = this.Create();
        this.Gate(organization, roomA);

        Task taskA = dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, roomA, 1), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None);
        Task taskB = dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, roomB, 1), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None);

        await taskB.WaitAsync(s_bound);
        Assert.False(taskA.IsCompleted);
        _ = Assert.Single(readerB.Received);
        Assert.Empty(readerA.Received);

        this.Release(organization, roomA);
        await taskA.WaitAsync(s_bound);
        _ = Assert.Single(readerA.Received);
    }

    [Fact]
    public async Task SameRoomId_InTwoOrganizations_AreIndependentLanes()
    {
        OrganizationId organizationA = RealtimeIds.NewOrganization();
        OrganizationId organizationB = RealtimeIds.NewOrganization();
        RoomId room = RoomId.NewVersion7();
        TestConnection readerA = await this.JoinAsync(organizationA, room);
        TestConnection readerB = await this.JoinAsync(organizationB, room);
        await using RoomTimelineDispatch dispatch = this.Create();
        this.Gate(organizationA, room);

        Task taskA = dispatch.EnqueueAsync(organizationA, RealtimeHelpers.Message(organizationA, room, 1), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None);
        Task taskB = dispatch.EnqueueAsync(organizationB, RealtimeHelpers.Message(organizationB, room, 1), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None);

        await taskB.WaitAsync(s_bound);
        Assert.False(taskA.IsCompleted);
        _ = Assert.Single(readerB.Received);
        Assert.Empty(readerA.Received);

        this.Release(organizationA, room);
        await taskA.WaitAsync(s_bound);
        _ = Assert.Single(readerA.Received);
    }

    [Fact]
    public async Task FailedItem_DoesNotStopLaterItemsOfTheRoom()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId room = RoomId.NewVersion7();
        TestConnection reader = await this.JoinAsync(organization, room);
        await using RoomTimelineDispatch dispatch = this.Create();

        _kit.Broadcaster.ThrowOnMulticast = true;
        await dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, room, 1), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None).WaitAsync(s_bound);
        _kit.Broadcaster.ThrowOnMulticast = false;
        await dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, room, 2), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None).WaitAsync(s_bound);

        Assert.Equal([2L], Seqs(reader));
    }

    [Fact]
    public async Task CallerCancellation_AbandonsTheWait_ButStillDelivers()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId room = RoomId.NewVersion7();
        TestConnection reader = await this.JoinAsync(organization, room);
        await using RoomTimelineDispatch dispatch = this.Create();
        this.Gate(organization, room);
        using CancellationTokenSource cts = new();

        Task task = dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, room, 1), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, cts.Token);
        await cts.CancelAsync();
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(s_bound));
        Assert.True(task.IsCanceled);
        Assert.Empty(reader.Received);

        this.Release(organization, room);
        await this.WaitForAsync(() => reader.Received.Count == 1);
        Assert.Equal([1L], Seqs(reader));
    }

    [Fact]
    public async Task DisposeAsync_WithQueuedItems_DeliversThemAll_ThenRejectsNewWork()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId room = RoomId.NewVersion7();
        TestConnection reader = await this.JoinAsync(organization, room);
        RoomTimelineDispatch dispatch = this.Create();
        this.Gate(organization, room);

        for (int seq = 1; seq <= 5; seq++)
        {
            _ = dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, room, seq), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None);
        }

        Task dispose = dispatch.DisposeAsync().AsTask();
        this.Release(organization, room);
        await dispose.WaitAsync(s_bound);

        Assert.Equal(Enumerable.Range(1, 5).Select(i => (long)i), Seqs(reader));
        Task late = dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, room, 6), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None);
        Assert.True(late.IsCanceled);
        Assert.Equal(0, dispatch.ActiveRoomCount);
        await dispatch.DisposeAsync();
    }

    [Fact]
    public async Task ManyDistinctRooms_Sequential_LeaveNoDispatcher()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        await using RoomTimelineDispatch dispatch = this.Create();

        for (int i = 0; i < 2000; i++)
        {
            RoomId room = RoomId.NewVersion7();
            await dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, room, 1), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None).WaitAsync(s_bound);
        }

        Assert.Equal(0, dispatch.ActiveRoomCount);
    }

    [Fact]
    public async Task ManyDistinctRooms_Concurrent_LeaveNoDispatcher()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        await using RoomTimelineDispatch dispatch = this.Create();

        Task[] all = [.. Enumerable.Range(0, 500).Select(_ => Task.Run(() =>
            dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, RoomId.NewVersion7(), 1), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None)))];
        await Task.WhenAll(all).WaitAsync(s_bound);

        Assert.Equal(0, dispatch.ActiveRoomCount);
    }

    [Fact]
    public async Task ActiveRoomCount_WhileRoomsAreGated_EqualsGatedRooms_ThenZero()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        await using RoomTimelineDispatch dispatch = this.Create();
        RoomId[] rooms = [.. Enumerable.Range(0, 25).Select(_ => RoomId.NewVersion7())];
        foreach (RoomId room in rooms)
        {
            _gates[RealtimeIds.Room(organization, room)] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        _kit.Broadcaster.BeforeMulticast = group => _gates.TryGetValue(group, out TaskCompletionSource? g) ? g.Task : Task.CompletedTask;
        Task[] pending = [.. rooms.Select(room => dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, room, 1), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None))];

        Assert.Equal(25, dispatch.ActiveRoomCount);
        foreach (RoomId room in rooms)
        {
            this.Release(organization, room);
        }

        await Task.WhenAll(pending).WaitAsync(s_bound);
        Assert.Equal(0, dispatch.ActiveRoomCount);
    }

    [Fact]
    public async Task Enqueue_RacingWithRetire_NeverLosesOrReordersItems()
    {
        for (int round = 0; round < 3; round++)
        {
            OrganizationId organization = RealtimeIds.NewOrganization();
            RoomId room = RoomId.NewVersion7();
            TestConnection reader = await this.JoinAsync(organization, room);
            await using RoomTimelineDispatch dispatch = this.Create();

            using CancellationTokenSource cts = new(s_bound);
            List<Task> pending = [];
            long seq = 0;
            for (int i = 0; i < 200; i++)
            {
                pending.Add(dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, room, ++seq), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None));
                await Task.Yield();
                pending.Add(dispatch.EnqueueAsync(organization, RealtimeHelpers.Message(organization, room, ++seq), MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, null, CancellationToken.None));
                cts.Token.ThrowIfCancellationRequested();
            }

            await Task.WhenAll(pending).WaitAsync(s_bound);

            Assert.Equal(Enumerable.Range(1, 400).Select(i => (long)i), Seqs(reader));
            Assert.Equal(0, dispatch.ActiveRoomCount);
        }
    }

    private async Task WaitForAsync(Func<bool> condition)
    {
        using CancellationTokenSource cts = new(s_bound);
        while (!condition())
        {
            await Task.Yield();
            cts.Token.ThrowIfCancellationRequested();
        }
    }
}
