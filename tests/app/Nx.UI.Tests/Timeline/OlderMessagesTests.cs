// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>Older messages in every room, what a jump leaves between it and the held rows, and late answers.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2012:Use ValueTasks correctly", Justification = "NSubstitute arranges Task-returning calls.")]
public sealed class OlderMessagesTests
{
    [Fact]
    public async Task InternalRoom_EveryMessageIsReachedOnceInOrder_AndTheStartIsShown()
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Assert.Equal(server.Ids(250, 450), HistoryServerDouble.Rows(vm));
        Assert.Empty(vm.MessageTimeline.TimelineEntries.OfType<HistoryStartEntryViewModel>());

        await HistoryServerDouble.ScrollToStartAsync(vm).ConfigureAwait(true);

        Assert.Equal(server.Ids(0, 450), HistoryServerDouble.Rows(vm));
        _ = Assert.IsType<HistoryStartEntryViewModel>(vm.MessageTimeline.TimelineEntries[0]);
        Assert.Equal(5, server.Asked.Count);
        Assert.False(vm.MessageTimeline.History.IsVisible);
    }

    [Fact]
    public async Task Channel_WelcomeStandsOnlyWhereNoOlderRowsAreKnown()
    {
        HistoryServerDouble server = new(ConversationKind.PrivateChannel);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        await vm.MessageTimeline.History.LoadNearTopAsync().ConfigureAwait(true);
        Assert.Empty(vm.MessageTimeline.TimelineEntries.OfType<GroupWelcomeEntryViewModel>());

        await HistoryServerDouble.ScrollToStartAsync(vm).ConfigureAwait(true);
        _ = Assert.Single(vm.MessageTimeline.TimelineEntries.OfType<GroupWelcomeEntryViewModel>());
        Assert.Empty(vm.MessageTimeline.TimelineEntries.OfType<HistoryStartEntryViewModel>());
    }

    [Fact]
    public async Task OnePageMore_KeepsTheRowObjectsThatDidNotChange()
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        MessageEntryViewModel[] before = [.. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Skip(1)];

        await vm.MessageTimeline.History.LoadNearTopAsync().ConfigureAwait(true);

        MessageEntryViewModel[] after = [.. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().TakeLast(before.Length)];
        Assert.All(before.Zip(after), static pair => Assert.Same(pair.First, pair.Second));
    }

    [Fact]
    public async Task ARoomThatFitsTheFirstPage_ShowsNeitherStripNorStartLine()
    {
        HistoryServerDouble server = new();
        server.All.RemoveRange(100, HistoryServerDouble.Count - 100);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        await HistoryServerDouble.ScrollToStartAsync(vm).ConfigureAwait(true);

        Assert.False(vm.MessageTimeline.History.IsVisible);
        Assert.Empty(vm.MessageTimeline.TimelineEntries.OfType<HistoryStartEntryViewModel>());
        _ = Assert.Single(server.Asked);
    }

    [Fact]
    public async Task AFailure_StopsLoadingByItself_AndTheButtonTriesAgain()
    {
        HistoryServerDouble server = new();
        server.Next.Enqueue(Task.FromResult(new RoomHistoryPage(OpStatus.Fault, false, [])));
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        ConversationHistoryViewModel history = vm.MessageTimeline.History;

        await HistoryServerDouble.ScrollToStartAsync(vm).ConfigureAwait(true);
        Assert.Equal(ConversationHistoryStripState.Failed, history.State);
        Assert.True(history.IsVisible);
        _ = Assert.Single(server.Asked);

        server.Time.Advance(ConversationHistoryViewModel.RetryCooldown);
        await history.LoadOlderCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(server.Ids(200, 450), HistoryServerDouble.Rows(vm));
        Assert.False(history.IsVisible);
    }

    [Fact]
    public async Task ARoomChangeDuringALoad_ChangesNothingInTheOtherRoom()
    {
        HistoryServerDouble server = new();
        TaskCompletionSource<RoomHistoryPage> answer = new();
        server.Next.Enqueue(answer.Task);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Task load = vm.MessageTimeline.History.LoadNearTopAsync();

        await vm.SelectRoomAsync(HistoryServerDouble.OtherRoom).ConfigureAwait(true);
        Guid[] other = HistoryServerDouble.Rows(vm);
        answer.SetResult(new RoomHistoryPage(OpStatus.Ok, true, [server.All[100]]));
        await load.ConfigureAwait(true);

        Assert.Equal(other, HistoryServerDouble.Rows(vm));
        await vm.SelectRoomAsync(HistoryServerDouble.Room).ConfigureAwait(true);
        Assert.Equal(server.Ids(250, 450), HistoryServerDouble.Rows(vm));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AJumpFarBack_ShowsAGap_AndFillingItFromThereGivesTheWholeRoom(bool forward)
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        await (await server.JumpAsync(vm, 60).ConfigureAwait(true)).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        _ = Assert.Single(Gaps(vm));

        for (int i = 0; i < 12 && Gaps(vm).Count > 0; i++)
        {
            await vm.MessageTimeline.History.LoadGapAsync(Gaps(vm)[0], forward).ConfigureAwait(true);
        }

        Assert.Empty(Gaps(vm));
        await HistoryServerDouble.ScrollToStartAsync(vm).ConfigureAwait(true);
        Assert.Equal(server.Ids(0, 450), HistoryServerDouble.Rows(vm));
    }

    [Fact]
    public async Task AGapThatFailed_WaitsAsTheStripDoes_ThenAPressLoadsIt()
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await (await server.JumpAsync(vm, 60).ConfigureAwait(true)).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        HistoryGapEntryViewModel gap = Gaps(vm)[0];
        server.Next.Enqueue(Task.FromResult(new RoomHistoryPage(OpStatus.RateLimited, false, [])));
        Assert.Equal("Còn tin nhắn chưa tải", gap.AccessibleName);

        await vm.MessageTimeline.History.LoadGapAsync(gap, forward: true).ConfigureAwait(true);
        Assert.True(gap.HasFailed);
        Assert.True(gap.IsCooling);
        server.Time.Advance(ConversationHistoryViewModel.RetryCooldown);
        int rows = HistoryServerDouble.Rows(vm).Length;
        gap.LoadCommand.Execute(null);

        Assert.False(gap.IsCooling);
        Assert.False(gap.HasFailed);
        Assert.True(HistoryServerDouble.Rows(vm).Length > rows);
    }

    [Fact]
    public async Task AJumpNextToTheHeldRows_ShowsNoGap()
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        await (await server.JumpAsync(vm, 245).ConfigureAwait(true)).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Empty(Gaps(vm));
        Assert.Equal(server.Ids(212, 450), HistoryServerDouble.Rows(vm));
    }

    [Fact]
    public async Task APushDuringAJump_IsKept()
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        TaskCompletionSource<RoomHistoryPage> window = new();
        server.Next.Enqueue(window.Task);
        Task shown = await server.JumpAsync(vm, 60).ConfigureAwait(true);
        ChatMessageItem pushed = HistoryServerDouble.Message(HistoryServerDouble.Room, 450);

        server.Session.MessageReceived += NSubstitute.Raise.Event<Action<ChatMessageItem>>(pushed);
        window.SetResult(new RoomHistoryPage(OpStatus.Ok, true, [server.All[60]]));
        await shown.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Equal(pushed.MessageId, HistoryServerDouble.Rows(vm)[^1]);
    }

    [Fact]
    public async Task AJumpAnsweredAfterAnotherRoomWasOpened_LeavesThatRoomAlone()
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        TaskCompletionSource<RoomHistoryPage> window = new();
        server.Next.Enqueue(window.Task);
        _ = await server.JumpAsync(vm, 60).ConfigureAwait(true);

        await vm.SelectRoomAsync(HistoryServerDouble.OtherRoom).ConfigureAwait(true);
        Guid[] other = HistoryServerDouble.Rows(vm);
        window.SetResult(new RoomHistoryPage(OpStatus.Ok, true, [server.All[60]]));

        Assert.Equal(other, HistoryServerDouble.Rows(vm));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APinOrUnpinAnsweredAfterAnotherRoomWasOpened_LeavesItsRows_AndTheHeldRowTakesIt(bool wasPinned)
    {
        HistoryServerDouble server = new();
        server.All[449] = server.All[449] with { IsPinned = wasPinned };
        TaskCompletionSource<OpStatus> answer = new();
        _ = server.Session.SetMessagePinnedAsync(default, default, default).ReturnsForAnyArgs(answer.Task);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Task toggle = ((IAsyncRelayCommand)Entry(vm, server.All[449].MessageId).TogglePinCommand).ExecuteAsync(null);

        await vm.SelectRoomAsync(HistoryServerDouble.OtherRoom).ConfigureAwait(true);
        Guid[] other = HistoryServerDouble.Rows(vm);
        answer.SetResult(OpStatus.Ok);
        await toggle.ConfigureAwait(true);

        Assert.Equal(other, HistoryServerDouble.Rows(vm));
        await vm.SelectRoomAsync(HistoryServerDouble.Room).ConfigureAwait(true);
        Assert.Equal(!wasPinned, Entry(vm, server.All[449].MessageId).IsPinned);
    }

    [Fact]
    public async Task AChangeOfAMessageNotHeld_IsNotShownAlone_AndPagingStillReachesEverything()
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        server.Session.MessageReceived += NSubstitute.Raise.Event<Action<ChatMessageItem>>(server.All[10] with { Body = "edited", ModSeq = 5000 });

        Assert.Equal(server.Ids(250, 450), HistoryServerDouble.Rows(vm));
        await HistoryServerDouble.ScrollToStartAsync(vm).ConfigureAwait(true);
        Assert.Equal(server.Ids(0, 450), HistoryServerDouble.Rows(vm));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReload_PutsTheReportedChangesOnOlderRows_OrDropsThemWhenWhatChangedIsNotKnown(bool limited)
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await vm.MessageTimeline.History.LoadNearTopAsync().ConfigureAwait(true);
        vm.MessageTimeline.UpdateScrollAtBottom(false);
        ChatMessageItem recalled = server.All[210] with { Body = string.Empty, IsRecalled = true, ModSeq = 5000 };
        _ = server.Session.SyncedChanges(HistoryServerDouble.Room).Returns(limited ? null : [recalled]);

        await vm.SyncWorkspaceAsync().ConfigureAwait(true);
        _ = await server.Session.Received(2).LoadMessagesAsync(HistoryServerDouble.Room, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        if (limited)
        {
            Assert.Equal(server.Ids(250, 450), HistoryServerDouble.Rows(vm));
        }
        else
        {
            Assert.Equal(server.Ids(200, 450), HistoryServerDouble.Rows(vm));
            Assert.True(Entry(vm, recalled.MessageId).IsRecalled);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecallArrivingWhileAnOlderPageLoads_WinsOverThePage(bool channelRow)
    {
        HistoryServerDouble server = new();
        TaskCompletionSource<RoomHistoryPage> answer = new();
        server.Next.Enqueue(answer.Task);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Task load = vm.MessageTimeline.History.LoadNearTopAsync();

        server.Session.MessageReceived += NSubstitute.Raise.Event<Action<ChatMessageItem>>(Recalled(server.All[230], channelRow));
        answer.SetResult(new RoomHistoryPage(OpStatus.Ok, true, server.All.GetRange(200, 50)));
        await load.ConfigureAwait(true);

        Assert.True(Entry(vm, server.All[230].MessageId).IsRecalled);
        Assert.False(Entry(vm, server.All[229].MessageId).IsRecalled);
    }

    [Fact]
    public async Task ARecallArrivingWhileAJumpLoads_WinsOverTheWindow()
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        TaskCompletionSource<RoomHistoryPage> window = new();
        server.Next.Enqueue(window.Task);
        Task shown = await server.JumpAsync(vm, 60).ConfigureAwait(true);

        server.Session.MessageReceived += NSubstitute.Raise.Event<Action<ChatMessageItem>>(Recalled(server.All[50], channelRow: false));
        window.SetResult(new RoomHistoryPage(OpStatus.Ok, true, server.All.GetRange(30, 37)));
        await shown.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.True(Entry(vm, server.All[50].MessageId).IsRecalled);
    }

    [Fact]
    public async Task ARecallArrivingWhileAGapLoads_WinsOverThePage()
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await (await server.JumpAsync(vm, 60).ConfigureAwait(true)).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        TaskCompletionSource<RoomHistoryPage> answer = new();
        server.Next.Enqueue(answer.Task);
        Task load = vm.MessageTimeline.History.LoadGapAsync(Gaps(vm)[0], forward: false);

        server.Session.MessageReceived += NSubstitute.Raise.Event<Action<ChatMessageItem>>(Recalled(server.All[220], channelRow: false));
        answer.SetResult(new RoomHistoryPage(OpStatus.Ok, true, server.All.GetRange(200, 50)));
        await load.ConfigureAwait(true);

        Assert.True(Entry(vm, server.All[220].MessageId).IsRecalled);
    }

    [Fact]
    public async Task AnOverseenRoom_SendsNoOlderOrJumpRequest()
    {
        HistoryServerDouble server = new(oversee: true);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        await HistoryServerDouble.ScrollToStartAsync(vm).ConfigureAwait(true);
        _ = await server.JumpAsync(vm, 60).ConfigureAwait(true);

        Assert.Empty(server.Asked);
    }

    [Fact]
    public async Task AnOverseenRoom_SendsNoGapRequest()
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await (await server.JumpAsync(vm, 60).ConfigureAwait(true)).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        HistoryGapEntryViewModel gap = Gaps(vm)[0];
        server.Asked.Clear();

        // The same room, now read under oversight: the gap row on screen is not a way to ask.
        vm.MessageTimeline.History.SetRoom(HistoryServerDouble.RoomItem(HistoryServerDouble.Room, ConversationKind.Direct) with { IsOverseeReadOnly = true });
        await vm.MessageTimeline.History.LoadGapAsync(gap, forward: true).ConfigureAwait(true);

        Assert.Empty(server.Asked);
    }

    [Fact]
    public async Task AnOlderPageWithNothingToShow_IsFollowedByTheNextOne()
    {
        HistoryServerDouble server = new();
        server.Next.Enqueue(Nothing());
        server.Next.Enqueue(Nothing());
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        await vm.MessageTimeline.History.LoadNearTopAsync().ConfigureAwait(true);

        Assert.Equal([753L, 703L, 653L], server.Asked);
        Assert.True(HistoryServerDouble.Rows(vm).Length > 200);
        Assert.False(vm.MessageTimeline.History.IsVisible);
    }

    [Fact]
    public async Task PagesThatKeepShowingNothing_StopAfterTheLimit_AndTheButtonGoesOn()
    {
        HistoryServerDouble server = new();
        for (int i = 0; i < ConversationHistoryViewModel.EmptyPageLimit; i++)
        {
            server.Next.Enqueue(Nothing());
        }

        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        ConversationHistoryViewModel history = vm.MessageTimeline.History;

        await HistoryServerDouble.ScrollToStartAsync(vm).ConfigureAwait(true);
        Assert.Equal(ConversationHistoryViewModel.EmptyPageLimit, server.Asked.Count);
        Assert.True(history.IsVisible);
        Assert.True(history.ShowAction);
        Assert.True(history.CanLoad);

        await history.LoadOlderCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(ConversationHistoryViewModel.EmptyPageLimit + 1, server.Asked.Count);
        Assert.True(HistoryServerDouble.Rows(vm).Length > 200);
        Assert.False(history.IsVisible);
    }

    [Fact]
    public async Task AGapPageWithNothingToShow_IsFollowedByTheNextOne()
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await (await server.JumpAsync(vm, 60).ConfigureAwait(true)).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        int rows = HistoryServerDouble.Rows(vm).Length;
        server.Asked.Clear();
        server.Next.Enqueue(Nothing());

        await vm.MessageTimeline.History.LoadGapAsync(Gaps(vm)[0], forward: true).ConfigureAwait(true);

        Assert.Equal(2, server.Asked.Count);
        Assert.True(HistoryServerDouble.Rows(vm).Length > rows);
    }

    [Fact]
    public async Task Messenger_LoadsTheStoredRows_ThenShowsTheStart()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.FacebookPage).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = h.Vm.ConfigureAwait(true);
        ChatMessageItem older = ChannelRecallMenuTimelineTests.Own() with { MessageId = Guid.CreateVersion7(), RoomSeq = -1 };
        _ = h.Session.ConversationHistoryClient!.LoadOlderAsync(default, default, default, default).ReturnsForAnyArgs(
            Page(ConversationHistoryLoadState.Messages, older),
            Page(ConversationHistoryLoadState.Unavailable));

        await HistoryServerDouble.ScrollToStartAsync(h.Vm).ConfigureAwait(true);

        Assert.Equal(older.MessageId, HistoryServerDouble.Rows(h.Vm)[0]);
        _ = Assert.IsType<HistoryStartEntryViewModel>(h.Vm.MessageTimeline.TimelineEntries[0]);
        Assert.False(h.Vm.MessageTimeline.History.IsVisible);
        _ = await h.Session.ConversationHistoryClient!.ReceivedWithAnyArgs(2).LoadOlderAsync(default, default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task ZaloGroup_ComingNearTheTopSendsNoRequest()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = h.Vm.ConfigureAwait(true);

        await HistoryServerDouble.ScrollToStartAsync(h.Vm).ConfigureAwait(true);

        _ = await h.Session.ConversationHistoryClient!.DidNotReceiveWithAnyArgs().LoadOlderAsync(default, default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Showcase_HasARoomWithMoreThanOnePage()
    {
        FakeWorkspaceSession showcase = new();
        await using ConfiguredAsyncDisposable scope = showcase.ConfigureAwait(true);
        bool found = false;
        foreach (ConversationRoomItem room in await showcase.LoadRoomsAsync().ConfigureAwait(true))
        {
            IReadOnlyList<ChatMessageItem> page = await showcase.LoadMessagesAsync(room.RoomId).ConfigureAwait(true);
            found |= page.Count > 0 && (await showcase.LoadRoomHistoryAsync(room.RoomId, page[0].RoomSeq, 50).ConfigureAwait(true)).HasMore;
        }

        Assert.True(found);
    }

    private static Task<ConversationHistoryPage> Page(ConversationHistoryLoadState state, params ChatMessageItem[] rows)
        => Task.FromResult(new ConversationHistoryPage(OpStatus.Ok, state, rows, Task.FromResult(ConversationHistoryFetchOutcome.Loaded)));

    private static Task<RoomHistoryPage> Nothing() => Task.FromResult(new RoomHistoryPage(OpStatus.Ok, true, []));

    // An internal row carries the change in ModSeq, a channel row in ChangeSeq.
    private static ChatMessageItem Recalled(ChatMessageItem message, bool channelRow) => message with
    {
        Body = string.Empty,
        IsRecalled = true,
        ModSeq = channelRow ? 0 : 5000,
        ChangeSeq = channelRow ? 5000 : 0,
    };

    private static List<HistoryGapEntryViewModel> Gaps(WorkspaceViewModel vm)
        => [.. vm.MessageTimeline.TimelineEntries.OfType<HistoryGapEntryViewModel>()];

    private static MessageEntryViewModel Entry(WorkspaceViewModel vm, Guid messageId)
        => vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == messageId);
}
