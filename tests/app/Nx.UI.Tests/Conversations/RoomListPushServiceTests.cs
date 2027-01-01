// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Shell.Services.Conversations;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Rooms;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Rooms.RoomSettings;
using Xunit;

namespace Nx.UI.Tests.Conversations;

[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomListPushServiceTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e001");

    private sealed class Rig : IDisposable
    {
        public Rig()
        {
            this.Service = new RoomListPushService(this.Socket, new LocalizationService(), this.Time, static () => Guid.Empty, (id, seq, mentions) => this.ReadState.Add((id, seq, mentions)));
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

        public IRoomSocketClient Socket { get; } = Substitute.For<IRoomSocketClient>();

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

    private static ChatRoomListPush Push(RoomListChangeKind kind) => new(s_room, kind, 5, 2);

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

    [Fact]
    public async Task OnPush_Joined_SyncsTheRooms()
    {
        using Rig r = new();

        r.Service.OnPush(Push(RoomListChangeKind.Joined));
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.IdleSignal.WaitAsync(1).ConfigureAwait(true);

        Assert.Equal(1, r.SyncCalls.Count);
        Assert.Equal(s_room, Assert.Single(Assert.Single(r.Rooms)).RoomId);
    }

    [Theory]
    [InlineData(RoomListChangeKind.Left)]
    [InlineData(RoomListChangeKind.RoomDeleted)]
    public void OnPush_LeftAndRoomDeleted_RaiseTheRemovalAtOnceWithoutSync(RoomListChangeKind kind)
    {
        using Rig r = new();
        List<(Guid, bool)> removed = [];
        r.Service.RoomRemoved += (id, own) => removed.Add((id, own));

        r.Service.OnPush(Push(kind));
        r.Time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal((s_room, false), Assert.Single(removed));
        Assert.Equal(0, r.SyncCalls.Count);
        Assert.Empty(r.Rooms);
    }

    [Theory]
    [InlineData(OpStatus.Ok, true)]
    [InlineData(OpStatus.Forbidden, false)]
    public async Task OnPush_Left_IsMarkedAsOwnOnlyAfterALeaveThatWorked(OpStatus status, bool expected)
    {
        using Rig r = new();
        List<bool> own = [];
        r.Service.RoomRemoved += (_, byThisDevice) => own.Add(byThisDevice);

        Assert.Equal(status, await r.Service.RunOwnRemovalAsync(s_room, () => Task.FromResult(status)).ConfigureAwait(true));
        r.Service.OnPush(Push(RoomListChangeKind.Left));

        Assert.Equal(expected, Assert.Single(own));
    }

    [Fact]
    public async Task OnPush_RemovalWhileTheSyncRuns_IsNotUndoneByTheOlderReply()
    {
        using Rig r = new();
        TaskCompletionSource<SyncRoomsOutcome> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        r.NextSync = () => gate.Task;
        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.SyncCalls.WaitAsync(1).ConfigureAwait(true);

        r.Service.OnPush(Push(RoomListChangeKind.Left));
        gate.SetResult(Ok());
        await r.IdleSignal.WaitAsync(1).ConfigureAwait(true);

        Assert.Empty(Assert.Single(r.Rooms));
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
