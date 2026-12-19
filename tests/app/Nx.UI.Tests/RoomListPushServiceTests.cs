// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Shell.Services;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests;

[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomListPushServiceTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e001");

    private sealed class Rig : IDisposable
    {
        public Rig(ILocalWorkspaceStore? store = null)
        {
            this.Store = new InMemoryLocalWorkspaceStore(time: this.Time);
            this.Service = new RoomListPushService(this.Socket, new LocalizationService(), this.Time, store ?? this.Store, (id, seq, mentions) => this.ReadState.Add((id, seq, mentions)));
            this.Service.PreferencesChanged += rooms =>
            {
                this.Rooms.Add(rooms);
                this.Raised.Increment();
            };
            this.Service.Idle += this.IdleSignal.Increment;
            _ = this.Socket.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ =>
            {
                this.SyncCalls.Increment();
                return this.NextSync();
            });
        }

        public SignalingTimeProvider Time { get; } = new(s_now);

        public IChatSocketClient Socket { get; } = Substitute.For<IChatSocketClient>();

        public InMemoryLocalWorkspaceStore Store { get; }

        public RoomListPushService Service { get; }

        public List<(Guid Id, long Seq, int Mentions)> ReadState { get; } = [];

        public List<IReadOnlyList<ConversationRoomItem>> Rooms { get; } = [];

        public CountSignal Raised { get; } = new();

        public CountSignal IdleSignal { get; } = new();

        public CountSignal SyncCalls { get; } = new();

        public Func<Task<SyncRoomsOutcome>> NextSync { get; set; } = () => Task.FromResult(Ok());

        public void Dispose() => this.Service.Dispose();
    }

    private static SyncRoomsOutcome Ok()
        => new(OpStatus.Ok, [new ChatRoomSummarySnapshot(s_room, RoomKind.PublicChannel, "kenh", string.Empty, Guid.Empty, 1, 2, RoomMemberRole.Member, 0, 0, 0, 0, IsPinned: true)]);

    private static ChatRoomListPush Push(RoomListChangeKind kind) => new(s_room, kind, 5, 2, 1);

    [Fact]
    public async Task OnPush_MetadataUpdated_SyncsRoomsOnceAfterCoalesceDelay()
    {
        using Rig r = new();

        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Time.Advance(RoomListPushService.CoalesceDelay - TimeSpan.FromMilliseconds(1));
        Assert.Equal(0, r.SyncCalls.Count);

        r.Time.Advance(TimeSpan.FromMilliseconds(1));
        await r.IdleSignal.WaitAsync(1).ConfigureAwait(true);

        Assert.Equal(1, r.SyncCalls.Count);
        ConversationRoomItem room = Assert.Single(Assert.Single(r.Rooms));
        Assert.True(room.IsPinned);
        Assert.Equal(s_room, room.RoomId);
    }

    [Fact]
    public async Task OnPush_BurstOfThree_CoalescesIntoOneSync()
    {
        using Rig r = new();

        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        Assert.Equal(1, r.Time.TimersCreated);
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.IdleSignal.WaitAsync(1).ConfigureAwait(true);
        r.Time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(1, r.Time.TimersCreated);
        Assert.Equal(1, r.SyncCalls.Count);
        _ = Assert.Single(r.Rooms);
    }

    [Fact]
    public async Task OnPush_PushDuringInFlightSync_RunsExactlyOneFollowUpSync()
    {
        using Rig r = new();
        TaskCompletionSource<SyncRoomsOutcome> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        r.NextSync = () => gate.Task;

        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.SyncCalls.WaitAsync(1).ConfigureAwait(true);

        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.NextSync = () => Task.FromResult(Ok());
        gate.SetResult(Ok());
        await r.Time.WaitForTimersAsync(2).ConfigureAwait(true);
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.IdleSignal.WaitAsync(1).ConfigureAwait(true);
        r.Time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(2, r.SyncCalls.Count);
        Assert.Equal(2, r.Raised.Count);
        Assert.Equal(2, r.Time.TimersCreated);
    }

    [Fact]
    public async Task OnPush_SyncFails_DoesNotThrowAndNextPushRetries()
    {
        using Rig r = new();
        r.NextSync = () => throw new InvalidOperationException("boom");

        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.IdleSignal.WaitAsync(1).ConfigureAwait(true);
        Assert.Equal(1, r.SyncCalls.Count);
        Assert.Empty(r.Rooms);

        r.NextSync = () => Task.FromResult(Ok());
        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.IdleSignal.WaitAsync(2).ConfigureAwait(true);

        Assert.Equal(2, r.SyncCalls.Count);
        _ = Assert.Single(r.Rooms);
    }

    [Fact]
    public async Task OnPush_SyncThrowsForeignCancellation_ReleasesTheLoopAndNextPushSyncsAgain()
    {
        using Rig r = new();
        using CancellationTokenSource foreign = new();
        await foreign.CancelAsync().ConfigureAwait(true);
        r.NextSync = () => throw new OperationCanceledException(foreign.Token);

        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.IdleSignal.WaitAsync(1).ConfigureAwait(true);
        Assert.Equal(1, r.SyncCalls.Count);
        Assert.Empty(r.Rooms);

        r.NextSync = () => Task.FromResult(Ok());
        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.IdleSignal.WaitAsync(2).ConfigureAwait(true);

        Assert.Equal(2, r.SyncCalls.Count);
        _ = Assert.Single(r.Rooms);
    }

    [Fact]
    public async Task OnPush_SyncNotOk_RaisesNothing()
    {
        using Rig r = new();
        r.NextSync = () => Task.FromResult(new SyncRoomsOutcome(OpStatus.Forbidden, []));

        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.IdleSignal.WaitAsync(1).ConfigureAwait(true);

        Assert.Equal(1, r.SyncCalls.Count);
        Assert.Empty(r.Rooms);
    }

    [Fact]
    public void OnPush_ReadStateUpdated_ForwardsToCallbackWithoutSync()
    {
        using Rig r = new();

        r.Service.OnPush(Push(RoomListChangeKind.ReadStateUpdated));
        r.Time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal((s_room, 5L, 2), Assert.Single(r.ReadState));
        Assert.Equal(0, r.Time.TimersCreated);
        Assert.Equal(0, r.SyncCalls.Count);
    }

    [Theory]
    [InlineData(RoomListChangeKind.Joined)]
    [InlineData(RoomListChangeKind.Left)]
    [InlineData(RoomListChangeKind.RoomDeleted)]
    public void OnPush_JoinedLeftAndRoomDeleted_AreIgnored(RoomListChangeKind kind)
    {
        using Rig r = new();

        r.Service.OnPush(Push(kind));
        r.Time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(0, r.Time.TimersCreated);
        Assert.Equal(0, r.SyncCalls.Count);
        Assert.Empty(r.ReadState);
        Assert.Empty(r.Rooms);
    }

    private static ConversationRoomItem RoomItem(Guid id) => new()
    {
        RoomId = id,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PublicChannel,
        Title = "kenh",
        LastActivityAtUtc = s_now,
    };

    private static StoredMessage StoredMsg(Guid roomId) => new(
        new ChatMessageItem
        {
            MessageId = Guid.NewGuid(),
            RoomId = roomId,
            RoomSeq = 1,
            SenderId = Guid.NewGuid(),
            SenderName = "An",
            Body = "hi",
            CreatedAtUtc = s_now,
        },
        1,
        0);

    private static async Task SeedAsync(Rig r, Guid roomId)
    {
        await r.Store.UpsertRoomAsync(RoomItem(roomId)).ConfigureAwait(true);
        await r.Store.UpsertMessagesAsync(roomId, [StoredMsg(roomId)]).ConfigureAwait(true);
    }

    [Fact]
    public async Task OnPush_Left_RemovesRoomFromLocalStore_AndDoesNotSyncRooms()
    {
        using Rig r = new();
        await SeedAsync(r, s_room).ConfigureAwait(true);

        r.Service.OnPush(Push(RoomListChangeKind.Left));
        r.Time.Advance(TimeSpan.FromSeconds(5));

        Assert.Empty(await r.Store.LoadRoomsAsync().ConfigureAwait(true));
        Assert.Empty(await r.Store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true));
        Assert.Equal(0, r.SyncCalls.Count);
        Assert.Equal(0, r.Time.TimersCreated);
    }

    [Fact]
    public async Task OnPush_RoomDeleted_RemovesRoomFromLocalStore()
    {
        using Rig r = new();
        await SeedAsync(r, s_room).ConfigureAwait(true);

        r.Service.OnPush(Push(RoomListChangeKind.RoomDeleted));
        r.Time.Advance(TimeSpan.FromSeconds(5));

        Assert.Empty(await r.Store.LoadRoomsAsync().ConfigureAwait(true));
        Assert.Empty(await r.Store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true));
        Assert.Equal(0, r.SyncCalls.Count);
        Assert.Equal(0, r.Time.TimersCreated);
    }

    [Fact]
    public async Task OnPush_LeftForOtherRoom_KeepsUnrelatedRoom()
    {
        using Rig r = new();
        Guid other = Guid.Parse("01930000-0000-7000-8000-00000000e002");
        await SeedAsync(r, s_room).ConfigureAwait(true);
        await SeedAsync(r, other).ConfigureAwait(true);

        r.Service.OnPush(Push(RoomListChangeKind.Left));

        ConversationRoomItem kept = Assert.Single(await r.Store.LoadRoomsAsync().ConfigureAwait(true));
        Assert.Equal(other, kept.RoomId);
        _ = Assert.Single(await r.Store.LoadMessagesAsync(other, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task OnPush_ReadStateAndMetadata_DoNotTouchLocalStore()
    {
        using Rig r = new();
        await SeedAsync(r, s_room).ConfigureAwait(true);

        r.Service.OnPush(Push(RoomListChangeKind.ReadStateUpdated));
        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.IdleSignal.WaitAsync(1).ConfigureAwait(true);

        Assert.Equal(s_room, Assert.Single(await r.Store.LoadRoomsAsync().ConfigureAwait(true)).RoomId);
        _ = Assert.Single(await r.Store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true));
    }

    [Fact]
    public void OnPush_Left_StoreThrows_IsSwallowed()
    {
        ILocalWorkspaceStore store = Substitute.For<ILocalWorkspaceStore>();
        _ = store.RemoveRoomAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("disk")));
        using Rig r = new(store);

        Exception? ex = Record.Exception(() => r.Service.OnPush(Push(RoomListChangeKind.Left)));

        Assert.Null(ex);
        _ = store.Received(1).RemoveRoomAsync(s_room, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Dispose_CancelsPendingSync()
    {
        Rig r = new();

        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Dispose();
        r.Time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(0, r.SyncCalls.Count);
    }
}
