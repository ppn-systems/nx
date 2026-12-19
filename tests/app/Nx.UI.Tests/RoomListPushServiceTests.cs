// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Shell.Services;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Xunit;

namespace Nx.UI.Tests;

[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomListPushServiceTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e001");

    private sealed class Rig : IDisposable
    {
        public Rig()
        {
            this.Service = new RoomListPushService(this.Socket, new LocalizationService(), this.Time, (id, seq, mentions) => this.ReadState.Add((id, seq, mentions)));
            this.Service.PreferencesChanged += this.Raised.Add;
            _ = this.Socket.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ => this.NextSync());
        }

        public FakeTimeProvider Time { get; } = new(s_now);

        public IChatSocketClient Socket { get; } = Substitute.For<IChatSocketClient>();

        public RoomListPushService Service { get; }

        public List<(Guid Id, long Seq, int Mentions)> ReadState { get; } = [];

        public List<IReadOnlyList<ConversationRoomItem>> Raised { get; } = [];

        public Func<Task<SyncRoomsOutcome>> NextSync { get; set; } = () => Task.FromResult(Ok());

        public int SyncCalls => this.Socket.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IChatSocketClient.SyncRoomsAsync));

        public void Dispose() => this.Service.Dispose();

        public async Task SettleAsync()
        {
            for (int i = 0; i < 25; i++)
            {
                await Task.Delay(2).ConfigureAwait(true);
            }
        }
    }

    private static SyncRoomsOutcome Ok()
        => new(OpStatus.Ok, [new ChatRoomSummarySnapshot(s_room, RoomKind.PublicChannel, "kenh", string.Empty, Guid.Empty, 1, 1, 2, RoomMemberRole.Member, 0, 0, 0, 0, IsPinned: true)]);

    private static ChatRoomListPush Push(RoomListChangeKind kind) => new(s_room, kind, 5, 2, 1);

    [Fact]
    public async Task OnPush_MetadataUpdated_SyncsRoomsOnceAfterCoalesceDelay()
    {
        using Rig r = new();

        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Time.Advance(RoomListPushService.CoalesceDelay - TimeSpan.FromMilliseconds(1));
        await r.SettleAsync().ConfigureAwait(true);
        Assert.Equal(0, r.SyncCalls);

        r.Time.Advance(TimeSpan.FromMilliseconds(1));
        await r.SettleAsync().ConfigureAwait(true);

        Assert.Equal(1, r.SyncCalls);
        ConversationRoomItem room = Assert.Single(Assert.Single(r.Raised));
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
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.SettleAsync().ConfigureAwait(true);
        r.Time.Advance(TimeSpan.FromSeconds(5));
        await r.SettleAsync().ConfigureAwait(true);

        Assert.Equal(1, r.SyncCalls);
        _ = Assert.Single(r.Raised);
    }

    [Fact]
    public async Task OnPush_PushDuringInFlightSync_RunsExactlyOneFollowUpSync()
    {
        using Rig r = new();
        TaskCompletionSource<SyncRoomsOutcome> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        r.NextSync = () => gate.Task;

        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.SettleAsync().ConfigureAwait(true);
        Assert.Equal(1, r.SyncCalls);

        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.NextSync = () => Task.FromResult(Ok());
        gate.SetResult(Ok());
        await r.SettleAsync().ConfigureAwait(true);
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.SettleAsync().ConfigureAwait(true);
        r.Time.Advance(TimeSpan.FromSeconds(5));
        await r.SettleAsync().ConfigureAwait(true);

        Assert.Equal(2, r.SyncCalls);
        Assert.Equal(2, r.Raised.Count);
    }

    [Fact]
    public async Task OnPush_SyncFails_DoesNotThrowAndNextPushRetries()
    {
        using Rig r = new();
        r.NextSync = () => throw new InvalidOperationException("boom");

        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.SettleAsync().ConfigureAwait(true);
        Assert.Equal(1, r.SyncCalls);
        Assert.Empty(r.Raised);

        r.NextSync = () => Task.FromResult(Ok());
        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.SettleAsync().ConfigureAwait(true);

        Assert.Equal(2, r.SyncCalls);
        _ = Assert.Single(r.Raised);
    }

    [Fact]
    public async Task OnPush_SyncNotOk_RaisesNothing()
    {
        using Rig r = new();
        r.NextSync = () => Task.FromResult(new SyncRoomsOutcome(OpStatus.Forbidden, []));

        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Time.Advance(RoomListPushService.CoalesceDelay);
        await r.SettleAsync().ConfigureAwait(true);

        Assert.Equal(1, r.SyncCalls);
        Assert.Empty(r.Raised);
    }

    [Fact]
    public async Task OnPush_ReadStateUpdated_ForwardsToCallbackWithoutSync()
    {
        using Rig r = new();

        r.Service.OnPush(Push(RoomListChangeKind.ReadStateUpdated));
        r.Time.Advance(TimeSpan.FromSeconds(5));
        await r.SettleAsync().ConfigureAwait(true);

        Assert.Equal((s_room, 5L, 2), Assert.Single(r.ReadState));
        Assert.Equal(0, r.SyncCalls);
    }

    [Theory]
    [InlineData(RoomListChangeKind.Joined)]
    [InlineData(RoomListChangeKind.Left)]
    [InlineData(RoomListChangeKind.RoomDeleted)]
    public async Task OnPush_JoinedLeftAndRoomDeleted_AreIgnored(RoomListChangeKind kind)
    {
        using Rig r = new();

        r.Service.OnPush(Push(kind));
        r.Time.Advance(TimeSpan.FromSeconds(5));
        await r.SettleAsync().ConfigureAwait(true);

        Assert.Equal(0, r.SyncCalls);
        Assert.Empty(r.ReadState);
        Assert.Empty(r.Raised);
    }

    [Fact]
    public async Task Dispose_CancelsPendingSync()
    {
        Rig r = new();

        r.Service.OnPush(Push(RoomListChangeKind.MetadataUpdated));
        r.Dispose();
        r.Time.Advance(TimeSpan.FromSeconds(5));
        await r.SettleAsync().ConfigureAwait(true);

        Assert.Equal(0, r.SyncCalls);
    }
}
