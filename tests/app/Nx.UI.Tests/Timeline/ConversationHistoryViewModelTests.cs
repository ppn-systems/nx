// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>Behaviour of <see cref="ConversationHistoryViewModel"/> against a fake history client and a fake clock.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view model owns only cancellation sources it disposes itself.")]
public sealed class ConversationHistoryViewModelTests
{
    private static readonly Guid s_roomA = Guid.Parse("01930000-0000-7000-8000-00000000e801");
    private static readonly Guid s_roomB = Guid.Parse("01930000-0000-7000-8000-00000000e802");

    [Fact]
    public void NotVisible_ForRoomsWithoutThePagingCapability()
    {
        Fixture f = new();
        foreach (ConversationRoomItem room in new[]
        {
            Room(s_roomA, ChannelKind.ZaloPersonal, group: false),
            Room(s_roomA, ChannelKind.FacebookPage, group: false),
            Room(s_roomA, null, group: false),
            Room(s_roomA, ChannelKind.ZaloPersonal, group: true) with { IsOverseeReadOnly = true },
        })
        {
            f.Vm.SetRoom(room);
            Assert.False(f.Vm.IsVisible);
            Assert.False(f.Vm.ShowAction);
        }

        ConversationHistoryViewModel noClient = new(null, new LocalizationService(), f.Time, static _ => 1, static (_, _) => { });
        noClient.SetRoom(Room(s_roomA, ChannelKind.ZaloPersonal, group: true));
        Assert.False(noClient.IsVisible);
    }

    [Fact]
    public void Visible_ForAZaloGroup()
    {
        Fixture f = new();

        f.Vm.SetRoom(Room(s_roomA, ChannelKind.ZaloPersonal, group: true));

        Assert.True(f.Vm.IsVisible);
        Assert.True(f.Vm.ShowAction);
        Assert.True(f.Vm.CanLoad);
        Assert.Equal(ConversationHistoryStripState.Idle, f.Vm.State);
        Assert.Equal(string.Empty, f.Vm.StatusText);
    }

    [Fact]
    public async Task Load_WithStoredRows_AppliesThemAndReturnsToIdle_UsingTheOldestSequencedSeqAsBeforeSeq()
    {
        Fixture f = new() { Oldest = 7 };
        f.Vm.SetRoom(Room(s_roomA, ChannelKind.ZaloPersonal, group: true));
        f.Client.Enqueue(Rows(-2, -1));

        await f.Vm.LoadOlderCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(ConversationHistoryStripState.Idle, f.Vm.State);
        Assert.Equal([(s_roomA, 7L, ConversationHistoryViewModel.PageLimit)], f.Client.Calls);
        (Guid roomId, IReadOnlyList<ChatMessageItem> items) = Assert.Single(f.Applied);
        Assert.Equal(s_roomA, roomId);
        Assert.Equal(2, items.Count);
        Assert.True(f.Vm.CanLoad);
    }

    [Fact]
    public async Task BeforeSeq_IsNegative_AfterAnEarlierLoad()
    {
        Fixture f = new() { Oldest = 1 };
        f.Vm.SetRoom(Room(s_roomA, ChannelKind.ZaloPersonal, group: true));
        f.Client.Enqueue(Rows(-2, -1));
        f.Client.Enqueue(Rows(-4, -3));

        await f.Vm.LoadOlderCommand.ExecuteAsync(null).ConfigureAwait(true);
        f.Oldest = -2;
        await f.Vm.LoadOlderCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal([1L, -2L], f.Client.Calls.ConvertAll(static c => c.BeforeSeq));
    }

    [Fact]
    public async Task Fetching_ThenExhausted_ShowsNothingMore_AndStaysSilentForThatRoomUntilRestart()
    {
        Fixture f = new();
        f.Vm.SetRoom(Room(s_roomA, ChannelKind.ZaloPersonal, group: true));
        f.Client.Enqueue(Fetching(ConversationHistoryFetchOutcome.Exhausted));

        await f.Vm.LoadOlderCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(ConversationHistoryStripState.NothingMore, f.Vm.State);
        Assert.Equal(new LocalizationService().HistoryNothingMore, f.Vm.StatusText);
        Assert.False(f.Vm.ShowAction);
        Assert.False(f.Vm.CanLoad);

        f.Vm.SetRoom(Room(s_roomB, ChannelKind.ZaloPersonal, group: true));
        Assert.Equal(ConversationHistoryStripState.Idle, f.Vm.State);
        f.Vm.SetRoom(Room(s_roomA, ChannelKind.ZaloPersonal, group: true));
        Assert.Equal(ConversationHistoryStripState.NothingMore, f.Vm.State);
        await f.Vm.LoadOlderCommand.ExecuteAsync(null).ConfigureAwait(true);
        _ = Assert.Single(f.Client.Calls);
    }

    [Fact]
    public async Task Fetching_ThenLoaded_RechecksAfterTwoSeconds_AndAppliesTheStoredRows()
    {
        Fixture f = new();
        f.Vm.SetRoom(Room(s_roomA, ChannelKind.ZaloPersonal, group: true));
        f.Client.Enqueue(Fetching(ConversationHistoryFetchOutcome.Loaded));
        f.Client.Enqueue(Rows(-1));

        Task load = f.Vm.LoadOlderCommand.ExecuteAsync(null);
        await Settle().ConfigureAwait(true);
        Assert.Equal(ConversationHistoryStripState.Loading, f.Vm.State);
        _ = Assert.Single(f.Client.Calls);

        await AdvanceUntilDoneAsync(f, load).ConfigureAwait(true);

        Assert.Equal(2, f.Client.Calls.Count);
        Assert.Equal(f.Client.Calls[0].BeforeSeq, f.Client.Calls[1].BeforeSeq);
        _ = Assert.Single(f.Applied);
        Assert.Equal(ConversationHistoryStripState.Idle, f.Vm.State);
    }

    [Fact]
    public async Task Fetching_ThenLoaded_ButNoRowsAfterThreeRechecks_EndsFailed()
    {
        Fixture f = new();
        f.Vm.SetRoom(Room(s_roomA, ChannelKind.ZaloPersonal, group: true));
        f.Client.Enqueue(Fetching(ConversationHistoryFetchOutcome.Loaded));
        for (int i = 0; i < ConversationHistoryViewModel.LoadedRecheckAttempts; i++)
        {
            f.Client.Enqueue(Fetching(ConversationHistoryFetchOutcome.Loaded));
        }

        Task load = f.Vm.LoadOlderCommand.ExecuteAsync(null);
        await AdvanceUntilDoneAsync(f, load).ConfigureAwait(true);

        Assert.Equal(1 + ConversationHistoryViewModel.LoadedRecheckAttempts, f.Client.Calls.Count);
        Assert.Empty(f.Applied);
        Assert.Equal(ConversationHistoryStripState.Failed, f.Vm.State);
        Assert.Equal(new LocalizationService().HistoryFailed, f.Vm.StatusText);
    }

    [Fact]
    public async Task Throttled_DisablesTheActionFor30Seconds_ThenReEnables()
    {
        Fixture f = new();
        f.Vm.SetRoom(Room(s_roomA, ChannelKind.ZaloPersonal, group: true));
        f.Client.Enqueue(Page(ConversationHistoryLoadState.Throttled, ConversationHistoryFetchOutcome.Throttled));

        await f.Vm.LoadOlderCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(ConversationHistoryStripState.Throttled, f.Vm.State);
        Assert.Equal(new LocalizationService().HistoryThrottled, f.Vm.StatusText);
        await AssertCooldownAsync(f).ConfigureAwait(true);
    }

    [Fact]
    public async Task SelectingTheSameRoomAgain_KeepsTheRunningCooldown()
    {
        Fixture f = new();
        ConversationRoomItem room = Room(s_roomA, ChannelKind.ZaloPersonal, group: true);
        f.Vm.SetRoom(room);
        f.Client.Enqueue(Page(ConversationHistoryLoadState.Throttled, ConversationHistoryFetchOutcome.Throttled));
        await f.Vm.LoadOlderCommand.ExecuteAsync(null).ConfigureAwait(true);

        f.Vm.SetRoom(room);

        Assert.False(f.Vm.CanLoad);
        Assert.Equal(ConversationHistoryStripState.Throttled, f.Vm.State);
    }

    [Fact]
    public async Task Failed_DisablesTheActionFor30Seconds()
    {
        Fixture f = new();
        f.Vm.SetRoom(Room(s_roomA, ChannelKind.ZaloPersonal, group: true));
        f.Client.Enqueue(Fetching(ConversationHistoryFetchOutcome.Failed));

        await f.Vm.LoadOlderCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(ConversationHistoryStripState.Failed, f.Vm.State);
        await AssertCooldownAsync(f).ConfigureAwait(true);
    }

    [Fact]
    public async Task Unavailable_ShowsTheUnavailableText()
    {
        Fixture f = new();
        f.Vm.SetRoom(Room(s_roomA, ChannelKind.ZaloPersonal, group: true));
        f.Client.Enqueue(Page(ConversationHistoryLoadState.Unavailable, ConversationHistoryFetchOutcome.Failed));

        await f.Vm.LoadOlderCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(ConversationHistoryStripState.Unavailable, f.Vm.State);
        Assert.Equal(new LocalizationService().HistoryUnavailable, f.Vm.StatusText);
    }

    [Fact]
    public async Task SecondClickWhileLoading_SendsNothing()
    {
        Fixture f = new();
        f.Vm.SetRoom(Room(s_roomA, ChannelKind.ZaloPersonal, group: true));
        TaskCompletionSource<ConversationHistoryPage> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Client.Enqueue(pending.Task);

        Task first = f.Vm.LoadOlderCommand.ExecuteAsync(null);
        Assert.True(f.Vm.IsLoading);
        Assert.False(f.Vm.CanLoad);
        Assert.False(f.Vm.LoadOlderCommand.CanExecute(null));
        await f.Vm.LoadOlderCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = Assert.Single(f.Client.Calls);
        pending.SetResult(RowsPage(-1));
        await first.ConfigureAwait(true);
        Assert.Equal(ConversationHistoryStripState.Idle, f.Vm.State);
    }

    [Fact]
    public async Task RoomSwitchDuringALoad_DropsTheLateResult()
    {
        Fixture f = new();
        f.Vm.SetRoom(Room(s_roomA, ChannelKind.ZaloPersonal, group: true));
        TaskCompletionSource<ConversationHistoryPage> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Client.Enqueue(pending.Task);
        Task load = f.Vm.LoadOlderCommand.ExecuteAsync(null);

        f.Vm.SetRoom(Room(s_roomB, ChannelKind.ZaloPersonal, group: true));
        pending.SetResult(RowsPage(-1));
        await load.ConfigureAwait(true);

        Assert.Empty(f.Applied);
        Assert.Equal(ConversationHistoryStripState.Idle, f.Vm.State);
        Assert.True(f.Vm.CanLoad);
    }

    [Fact]
    public async Task NoSequencedRowYet_LoadIsANoOp()
    {
        Fixture f = new() { Oldest = null };
        f.Vm.SetRoom(Room(s_roomA, ChannelKind.ZaloPersonal, group: true));

        await f.Vm.LoadOlderCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Empty(f.Client.Calls);
        Assert.Equal(ConversationHistoryStripState.Idle, f.Vm.State);
    }

    [Fact]
    public void StatusAndActionText_AreLocalizedInViValueAndEnValue_AndFollowLocaleChange()
    {
        LocalizationService loc = new();
        Fixture f = new(loc);
        f.Vm.SetRoom(Room(s_roomA, ChannelKind.ZaloPersonal, group: true));
        List<string?> raised = [];
        f.Vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Assert.Equal("Tải tin nhắn cũ hơn", f.Vm.ActionText);
        loc.Locale = AppLocale.English;
        f.Vm.RefreshLocalizedText();

        Assert.Equal("Load older messages", f.Vm.ActionText);
        Assert.Contains(nameof(ConversationHistoryViewModel.ActionText), raised);
        Assert.Contains(nameof(ConversationHistoryViewModel.StatusText), raised);

        Assert.Equal("Loading older messages…", loc.HistoryLoading);
        Assert.Equal("No older messages from this channel.", loc.HistoryNothingMore);
        Assert.Equal("The channel is rate limiting. Try again in a few minutes.", loc.HistoryThrottled);
        Assert.Equal("Could not load older messages. Try again.", loc.HistoryFailed);
        Assert.Equal("Older messages cannot be loaded from this channel right now.", loc.HistoryUnavailable);
        loc.Locale = AppLocale.Vietnamese;
        Assert.Equal("Đang tải tin nhắn cũ hơn…", loc.HistoryLoading);
        Assert.Equal("Không còn tin nhắn cũ hơn từ kênh này.", loc.HistoryNothingMore);
        Assert.Equal("Kênh đang giới hạn tần suất. Hãy thử lại sau ít phút.", loc.HistoryThrottled);
        Assert.Equal("Không tải được tin nhắn cũ hơn. Hãy thử lại.", loc.HistoryFailed);
        Assert.Equal("Hiện chưa thể tải thêm tin nhắn cũ từ kênh này.", loc.HistoryUnavailable);
    }

    private static async Task AssertCooldownAsync(Fixture f)
    {
        Assert.False(f.Vm.CanLoad);
        Assert.False(f.Vm.LoadOlderCommand.CanExecute(null));
        f.Time.Advance(ConversationHistoryViewModel.RetryCooldown - TimeSpan.FromSeconds(1));
        await Settle().ConfigureAwait(true);
        Assert.False(f.Vm.CanLoad);
        f.Time.Advance(TimeSpan.FromSeconds(1));
        await WaitUntilAsync(() => f.Vm.CanLoad).ConfigureAwait(true);
        Assert.True(f.Vm.CanLoad);
        Assert.True(f.Vm.LoadOlderCommand.CanExecute(null));
    }

    // Advances the fake clock by one recheck delay once the view model has actually registered a timer on it, until the load
    // finishes. An advance before the timer exists would be lost and the load would wait on the fake clock forever.
    private static async Task AdvanceUntilDoneAsync(Fixture f, Task load)
    {
        int consumed = 0;
        while (!load.IsCompleted)
        {
            await WaitUntilAsync(() => load.IsCompleted || f.Time.TimersCreated > consumed).ConfigureAwait(true);
            if (load.IsCompleted)
            {
                break;
            }

            consumed = f.Time.TimersCreated;
            f.Time.Advance(ConversationHistoryViewModel.LoadedRecheckDelay);
        }

        await load.ConfigureAwait(true);
    }

    private static async Task Settle()
    {
        for (int i = 0; i < 50; i++)
        {
            await Task.Yield();
        }
    }

    // Continuations of the fake clock may run on the thread pool, which a busy machine serves late: the bound is a time, not
    // a number of turns.
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        long started = Stopwatch.GetTimestamp();
        while (!condition() && Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(30))
        {
            await Task.Delay(1).ConfigureAwait(true);
        }

        Assert.True(condition(), "The condition never became true; the code under test is not waiting on the fake clock.");
    }

    private static ConversationRoomItem Room(Guid id, ChannelKind? kind, bool group)
        => new()
        {
            RoomId = id,
            Section = kind is null ? WorkspaceSection.InternalChat : WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = kind,
            IsGroup = group,
            Title = "Nhóm",
        };

    private static Task<ConversationHistoryPage> Rows(params long[] seqs) => Task.FromResult(RowsPage(seqs));

    private static ConversationHistoryPage RowsPage(params long[] seqs)
    {
        List<ChatMessageItem> items = [];
        foreach (long seq in seqs)
        {
            items.Add(new ChatMessageItem { MessageId = Guid.CreateVersion7(), RoomId = s_roomA, RoomSeq = seq, SenderId = Guid.Empty, SenderName = "Khách", Body = "m" });
        }

        return new ConversationHistoryPage(OpStatus.Ok, ConversationHistoryLoadState.Messages, items, Task.FromResult(ConversationHistoryFetchOutcome.Loaded));
    }

    private static Task<ConversationHistoryPage> Fetching(ConversationHistoryFetchOutcome outcome)
        => Task.FromResult(new ConversationHistoryPage(OpStatus.Ok, ConversationHistoryLoadState.Fetching, [], Task.FromResult(outcome)));

    private static Task<ConversationHistoryPage> Page(ConversationHistoryLoadState state, ConversationHistoryFetchOutcome finished)
        => Task.FromResult(new ConversationHistoryPage(OpStatus.Ok, state, [], Task.FromResult(finished)));

    // Counts the timers created on the fake clock so a test knows when the code under test is really waiting on it.
    private sealed class CountingTimeProvider : FakeTimeProvider
    {
        private int _timersCreated;

        public CountingTimeProvider(DateTimeOffset start)
            : base(start)
        {
        }

        public int TimersCreated => Volatile.Read(ref _timersCreated);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            // Counted once it exists: an advance before that would not fire it.
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            _ = Interlocked.Increment(ref _timersCreated);
            return timer;
        }
    }

    private sealed class FakeClient : IConversationHistoryClient
    {
        private readonly Queue<Task<ConversationHistoryPage>> _replies = new();

        public List<(Guid RoomId, long BeforeSeq, int Limit)> Calls { get; } = [];

        public void Enqueue(Task<ConversationHistoryPage> reply) => _replies.Enqueue(reply);

        public Task<ConversationHistoryPage> LoadOlderAsync(Guid roomId, long beforeRoomSeq, int limit, CancellationToken ct = default)
        {
            this.Calls.Add((roomId, beforeRoomSeq, limit));
            return _replies.Dequeue();
        }
    }

    private sealed class Fixture
    {
        public Fixture(LocalizationService? loc = null)
        {
            this.Time = new CountingTimeProvider(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero));
            this.Client = new FakeClient();
            this.Vm = new ConversationHistoryViewModel(
                this.Client,
                loc ?? new LocalizationService(),
                this.Time,
                _ => this.Oldest,
                (id, items) => this.Applied.Add((id, items)));
        }

        public CountingTimeProvider Time { get; }

        public FakeClient Client { get; }

        public ConversationHistoryViewModel Vm { get; }

        public long? Oldest { get; set; } = 1;

        public List<(Guid RoomId, IReadOnlyList<ChatMessageItem> Items)> Applied { get; } = [];
    }
}
