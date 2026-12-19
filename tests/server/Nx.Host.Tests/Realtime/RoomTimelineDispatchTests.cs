// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.S2C;
using Nx.Contracts.Chat;
using Nx.Domain.Identifiers;
using Nx.Handlers.Realtime;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class RoomTimelineDispatchTests
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(10);

    private readonly RealtimeTestKit _kit = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _gates = new();

    private RoomTimelineDispatch Create() => new(_kit.Hub, _kit.Broadcaster, _kit.Groups);

    private static long[] Seqs(TestConnection c) => [.. c.Received.Select(p => RoomTimelineEvent.Deserialize(p.Bytes).RoomSeq)];

    private void Gate(OrganizationId org, RoomId room)
    {
        _gates[RealtimeIds.Room(org, room)] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _kit.Broadcaster.BeforeMulticast = group => _gates.TryGetValue(group, out TaskCompletionSource? g) ? g.Task : Task.CompletedTask;
    }

    private void Release(OrganizationId org, RoomId room) => _gates[RealtimeIds.Room(org, room)].SetResult();

    private async Task<TestConnection> JoinAsync(OrganizationId org, RoomId room)
    {
        TestConnection reader = _kit.Connect(org, RealtimeIds.NewMember());
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Room(org, room), reader.Connection, CancellationToken.None).ConfigureAwait(false);
        return reader;
    }

    [Fact]
    public async Task SameRoom_GatedFirstItem_DeliversAllItemsInEnqueueOrder()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        RoomId room = RoomId.NewVersion7();
        TestConnection reader = await this.JoinAsync(org, room);
        await using RoomTimelineDispatch dispatch = this.Create();
        this.Gate(org, room);

        List<Task> pending = [];
        for (int seq = 1; seq <= 50; seq++)
        {
            pending.Add(dispatch.EnqueueAsync(org, RealtimeHelpers.Message(org, room, seq), RoomTimelineEventKind.MessageCreated, null, CancellationToken.None));
        }

        Assert.Empty(reader.Received);
        this.Release(org, room);
        await Task.WhenAll(pending).WaitAsync(s_bound);

        Assert.Equal(Enumerable.Range(1, 50).Select(i => (long)i), Seqs(reader));
    }

    [Fact]
    public async Task SameRoom_ConcurrentProducersForDifferentRooms_EachRoomInOrder()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        RoomId[] rooms = [.. Enumerable.Range(0, 8).Select(_ => RoomId.NewVersion7())];
        TestConnection[] readers = new TestConnection[rooms.Length];
        for (int i = 0; i < rooms.Length; i++)
        {
            readers[i] = await this.JoinAsync(org, rooms[i]);
        }

        await using RoomTimelineDispatch dispatch = this.Create();
        Task[] producers = [.. rooms.Select(room => Task.Run(async () =>
        {
            List<Task> pending = [];
            for (int seq = 1; seq <= 100; seq++)
            {
                pending.Add(dispatch.EnqueueAsync(org, RealtimeHelpers.Message(org, room, seq), RoomTimelineEventKind.MessageCreated, null, CancellationToken.None));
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
        OrganizationId org = RealtimeIds.NewOrg();
        RoomId roomA = RoomId.NewVersion7();
        RoomId roomB = RoomId.NewVersion7();
        TestConnection readerA = await this.JoinAsync(org, roomA);
        TestConnection readerB = await this.JoinAsync(org, roomB);
        await using RoomTimelineDispatch dispatch = this.Create();
        this.Gate(org, roomA);

        Task taskA = dispatch.EnqueueAsync(org, RealtimeHelpers.Message(org, roomA, 1), RoomTimelineEventKind.MessageCreated, null, CancellationToken.None);
        Task taskB = dispatch.EnqueueAsync(org, RealtimeHelpers.Message(org, roomB, 1), RoomTimelineEventKind.MessageCreated, null, CancellationToken.None);

        await taskB.WaitAsync(s_bound);
        Assert.False(taskA.IsCompleted);
        _ = Assert.Single(readerB.Received);
        Assert.Empty(readerA.Received);

        this.Release(org, roomA);
        await taskA.WaitAsync(s_bound);
        _ = Assert.Single(readerA.Received);
    }

    [Fact]
    public async Task SameRoomId_InTwoOrganizations_AreIndependentLanes()
    {
        OrganizationId orgA = RealtimeIds.NewOrg();
        OrganizationId orgB = RealtimeIds.NewOrg();
        RoomId room = RoomId.NewVersion7();
        TestConnection readerA = await this.JoinAsync(orgA, room);
        TestConnection readerB = await this.JoinAsync(orgB, room);
        await using RoomTimelineDispatch dispatch = this.Create();
        this.Gate(orgA, room);

        Task taskA = dispatch.EnqueueAsync(orgA, RealtimeHelpers.Message(orgA, room, 1), RoomTimelineEventKind.MessageCreated, null, CancellationToken.None);
        Task taskB = dispatch.EnqueueAsync(orgB, RealtimeHelpers.Message(orgB, room, 1), RoomTimelineEventKind.MessageCreated, null, CancellationToken.None);

        await taskB.WaitAsync(s_bound);
        Assert.False(taskA.IsCompleted);
        _ = Assert.Single(readerB.Received);
        Assert.Empty(readerA.Received);

        this.Release(orgA, room);
        await taskA.WaitAsync(s_bound);
        _ = Assert.Single(readerA.Received);
    }

    [Fact]
    public async Task FailedItem_DoesNotStopLaterItemsOfTheRoom()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        RoomId room = RoomId.NewVersion7();
        TestConnection reader = await this.JoinAsync(org, room);
        await using RoomTimelineDispatch dispatch = this.Create();

        _kit.Broadcaster.ThrowOnMulticast = true;
        await dispatch.EnqueueAsync(org, RealtimeHelpers.Message(org, room, 1), RoomTimelineEventKind.MessageCreated, null, CancellationToken.None).WaitAsync(s_bound);
        _kit.Broadcaster.ThrowOnMulticast = false;
        await dispatch.EnqueueAsync(org, RealtimeHelpers.Message(org, room, 2), RoomTimelineEventKind.MessageCreated, null, CancellationToken.None).WaitAsync(s_bound);

        Assert.Equal([2L], Seqs(reader));
    }

    [Fact]
    public async Task CallerCancellation_AbandonsTheWait_ButStillDelivers()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        RoomId room = RoomId.NewVersion7();
        TestConnection reader = await this.JoinAsync(org, room);
        await using RoomTimelineDispatch dispatch = this.Create();
        this.Gate(org, room);
        using CancellationTokenSource cts = new();

        Task task = dispatch.EnqueueAsync(org, RealtimeHelpers.Message(org, room, 1), RoomTimelineEventKind.MessageCreated, null, cts.Token);
        await cts.CancelAsync();
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(s_bound));
        Assert.True(task.IsCanceled);
        Assert.Empty(reader.Received);

        this.Release(org, room);
        await this.WaitForAsync(() => reader.Received.Count == 1);
        Assert.Equal([1L], Seqs(reader));
    }

    [Fact]
    public async Task DisposeAsync_WithQueuedItems_DeliversThemAll_ThenRejectsNewWork()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        RoomId room = RoomId.NewVersion7();
        TestConnection reader = await this.JoinAsync(org, room);
        RoomTimelineDispatch dispatch = this.Create();
        this.Gate(org, room);

        for (int seq = 1; seq <= 5; seq++)
        {
            _ = dispatch.EnqueueAsync(org, RealtimeHelpers.Message(org, room, seq), RoomTimelineEventKind.MessageCreated, null, CancellationToken.None);
        }

        Task dispose = dispatch.DisposeAsync().AsTask();
        this.Release(org, room);
        await dispose.WaitAsync(s_bound);

        Assert.Equal(Enumerable.Range(1, 5).Select(i => (long)i), Seqs(reader));
        Task late = dispatch.EnqueueAsync(org, RealtimeHelpers.Message(org, room, 6), RoomTimelineEventKind.MessageCreated, null, CancellationToken.None);
        Assert.True(late.IsCanceled);
        Assert.Equal(0, dispatch.ActiveRoomCount);
        await dispatch.DisposeAsync();
    }

    [Fact]
    public async Task ManyDistinctRooms_Sequential_LeaveNoDispatcher()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        await using RoomTimelineDispatch dispatch = this.Create();

        for (int i = 0; i < 2000; i++)
        {
            RoomId room = RoomId.NewVersion7();
            await dispatch.EnqueueAsync(org, RealtimeHelpers.Message(org, room, 1), RoomTimelineEventKind.MessageCreated, null, CancellationToken.None).WaitAsync(s_bound);
        }

        Assert.Equal(0, dispatch.ActiveRoomCount);
    }

    [Fact]
    public async Task ManyDistinctRooms_Concurrent_LeaveNoDispatcher()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        await using RoomTimelineDispatch dispatch = this.Create();

        Task[] all = [.. Enumerable.Range(0, 500).Select(_ => Task.Run(() =>
            dispatch.EnqueueAsync(org, RealtimeHelpers.Message(org, RoomId.NewVersion7(), 1), RoomTimelineEventKind.MessageCreated, null, CancellationToken.None)))];
        await Task.WhenAll(all).WaitAsync(s_bound);

        Assert.Equal(0, dispatch.ActiveRoomCount);
    }

    [Fact]
    public async Task ActiveRoomCount_WhileRoomsAreGated_EqualsGatedRooms_ThenZero()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        await using RoomTimelineDispatch dispatch = this.Create();
        RoomId[] rooms = [.. Enumerable.Range(0, 25).Select(_ => RoomId.NewVersion7())];
        foreach (RoomId room in rooms)
        {
            _gates[RealtimeIds.Room(org, room)] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        _kit.Broadcaster.BeforeMulticast = group => _gates.TryGetValue(group, out TaskCompletionSource? g) ? g.Task : Task.CompletedTask;
        Task[] pending = [.. rooms.Select(room => dispatch.EnqueueAsync(org, RealtimeHelpers.Message(org, room, 1), RoomTimelineEventKind.MessageCreated, null, CancellationToken.None))];

        Assert.Equal(25, dispatch.ActiveRoomCount);
        foreach (RoomId room in rooms)
        {
            this.Release(org, room);
        }

        await Task.WhenAll(pending).WaitAsync(s_bound);
        Assert.Equal(0, dispatch.ActiveRoomCount);
    }

    [Fact]
    public async Task Enqueue_RacingWithRetire_NeverLosesOrReordersItems()
    {
        for (int round = 0; round < 3; round++)
        {
            OrganizationId org = RealtimeIds.NewOrg();
            RoomId room = RoomId.NewVersion7();
            TestConnection reader = await this.JoinAsync(org, room);
            await using RoomTimelineDispatch dispatch = this.Create();

            using CancellationTokenSource cts = new(s_bound);
            List<Task> pending = [];
            long seq = 0;
            for (int i = 0; i < 200; i++)
            {
                pending.Add(dispatch.EnqueueAsync(org, RealtimeHelpers.Message(org, room, ++seq), RoomTimelineEventKind.MessageCreated, null, CancellationToken.None));
                await Task.Yield();
                pending.Add(dispatch.EnqueueAsync(org, RealtimeHelpers.Message(org, room, ++seq), RoomTimelineEventKind.MessageCreated, null, CancellationToken.None));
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
