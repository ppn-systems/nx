// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.History;

/// <summary>Tapping a quote or the pinned banner, also for a message older than the timeline holds.</summary>
public sealed class ReferencedMessageJumpTests
{
    // 700 messages with the newest 200 held: the message 100 is 500 rows older than the oldest of those.
    private const int Count = 700;
    private const int Far = 100;
    private const int Last = Count - 1;

    private static readonly LocalizationService s_loc = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tap_AMessage500RowsBack_ShowsItHighlightedWithAGapBeforeTheNewest(bool banner)
    {
        HistoryServerDouble server = Server(Far, banner);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        List<TimelineEntryViewModel> scrolledTo = Scrolls(vm);

        Tap(server, vm, banner);

        Assert.Equal([server.All[Far].MessageId], server.AskedAround);
        Assert.Equal(server.All[Far].MessageId, Highlighted(vm));
        Assert.Equal(server.All[Far].MessageId, Assert.IsType<MessageEntryViewModel>(Assert.Single(scrolledTo)).MessageId);
        List<TimelineEntryViewModel> entries = [.. vm.MessageTimeline.TimelineEntries];
        int gap = entries.FindIndex(static e => e is HistoryGapEntryViewModel);
        Assert.InRange(gap, 1, entries.Count - 2);
        Assert.True(entries.FindIndex(e => e is MessageEntryViewModel m && m.MessageId == server.All[Far].MessageId) < gap);
        Assert.True(entries.FindIndex(e => e is MessageEntryViewModel m && m.MessageId == server.All[Count - 200].MessageId) > gap);
        Assert.Equal(string.Empty, vm.ActionBanner.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tap_AMessageNextToTheHeldRows_LeavesNoGap(bool banner)
    {
        int near = Count - 205;
        HistoryServerDouble server = Server(near, banner);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Tap(server, vm, banner);

        Assert.Equal(server.All[near].MessageId, Highlighted(vm));
        Assert.DoesNotContain(vm.MessageTimeline.TimelineEntries, static e => e is HistoryGapEntryViewModel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tap_AMessageOnScreen_AsksNothing(bool banner)
    {
        HistoryServerDouble server = Server(Last - 10, banner);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Tap(server, vm, banner);

        Assert.Equal(server.All[Last - 10].MessageId, Highlighted(vm));
        Assert.Empty(server.AskedAround);
    }

    [Fact]
    public async Task Tap_ARecalledMessage_ShowsItsTombstone()
    {
        HistoryServerDouble server = Server(Far, banner: false);
        server.All[Far] = server.All[Far] with { IsRecalled = true, Body = string.Empty };
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Tap(server, vm, banner: false);

        Assert.True(Row(vm, server.All[Far].MessageId).Model.Message.IsRecalled);
        Assert.Equal(server.All[Far].MessageId, Highlighted(vm));
    }

    public enum Failure
    {
        NoSuchMessage,
        RateLimited,
        Fault,
        Thrown,
        TimedOut,
    }

    [Theory]
    [InlineData(Failure.NoSuchMessage)]
    [InlineData(Failure.RateLimited)]
    [InlineData(Failure.Fault)]
    [InlineData(Failure.Thrown)]
    [InlineData(Failure.TimedOut)]
    public async Task Tap_ThatBringsNothing_SaysWhatHappened(Failure failure)
    {
        HistoryServerDouble server = Server(Far, banner: false);
        server.NextAround.Enqueue(Answer(failure));
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        List<TimelineEntryViewModel> scrolledTo = Scrolls(vm);

        Tap(server, vm, banner: false);

        string expected = failure switch
        {
            Failure.NoSuchMessage => s_loc.SearchMessageUnavailable,
            Failure.RateLimited => s_loc.RateLimitedNotice,
            Failure.TimedOut => s_loc.ActionUnconfirmedNotice,
            Failure.Fault or Failure.Thrown or _ => s_loc.ActionFailedNotice,
        };
        Assert.Equal(expected, vm.ActionBanner.Text);
        Assert.Empty(scrolledTo);
        Assert.True(vm.MessageTimeline.IsAtBottom);
        Assert.False(vm.MessageTimeline.ShowsFloatingPill);
    }

    public enum Overtaken
    {
        LeftAndCameBack,
        PhoneBackToTheList,
        SecondTap,
        SearchJump,
    }

    [Theory]
    [InlineData(Overtaken.LeftAndCameBack, false)]
    [InlineData(Overtaken.LeftAndCameBack, true)]
    [InlineData(Overtaken.PhoneBackToTheList, false)]
    [InlineData(Overtaken.SecondTap, false)]
    [InlineData(Overtaken.SecondTap, true)]
    [InlineData(Overtaken.SearchJump, false)]
    public async Task AnAnswer_AfterTheReaderMovedOn_ScrollsHighlightsAndSaysNothing(Overtaken what, bool thrown)
    {
        HistoryServerDouble server = Server(Far, banner: false);
        TaskCompletionSource<RoomHistoryPage> answer = new();
        server.NextAround.Enqueue(answer.Task);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Tap(server, vm, banner: false);

        Guid highlighted = Guid.Empty;
        switch (what)
        {
            case Overtaken.LeftAndCameBack:
                await vm.SelectRoomAsync(HistoryServerDouble.OtherRoom).ConfigureAwait(true);
                await vm.SelectRoomAsync(HistoryServerDouble.Room).ConfigureAwait(true);
                break;
            case Overtaken.PhoneBackToTheList:
                vm.Navigation.IsMobileConversationOpen = false;
                break;
            case Overtaken.SecondTap:
                Row(vm, server.All[Last - 3].MessageId).JumpToQuoteCommand.Execute(null);
                highlighted = server.All[Last - 20].MessageId;
                break;
            case Overtaken.SearchJump:
            default:
                await (await server.JumpAsync(vm, Last - 30).ConfigureAwait(true)).ConfigureAwait(true);
                highlighted = server.All[Last - 30].MessageId;
                break;
        }

        List<TimelineEntryViewModel> scrolledTo = Scrolls(vm);
        Guid[] rows = HistoryServerDouble.Rows(vm);
        if (thrown)
        {
            answer.SetException(new InvalidOperationException("refused"));
        }
        else
        {
            answer.SetResult(server.Around(HistoryServerDouble.Room, server.All[Far].MessageId));
        }

        Assert.Empty(scrolledTo);
        Assert.Equal(highlighted, Highlighted(vm));
        Assert.Equal(string.Empty, vm.ActionBanner.Text);
        Assert.Equal(rows, HistoryServerDouble.Rows(vm));
    }

    [Fact]
    public async Task ASearchJumpOvertakenByATap_MovesNothingAndSaysNothing()
    {
        HistoryServerDouble server = Server(Last - 10, banner: false);
        TaskCompletionSource<RoomHistoryPage> window = new();
        server.Next.Enqueue(window.Task);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        _ = await server.JumpAsync(vm, Far).ConfigureAwait(true);
        Tap(server, vm, banner: false);
        List<TimelineEntryViewModel> scrolledTo = Scrolls(vm);

        window.SetResult(new RoomHistoryPage(OpStatus.Ok, true, server.All.GetRange(Far - 30, 37)));

        Assert.Empty(scrolledTo);
        Assert.Equal(server.All[Last - 10].MessageId, Highlighted(vm));
        Assert.Equal(string.Empty, vm.MessageTimeline.InChatSearch.Notice);
    }

    [Fact]
    public async Task OnAPhone_ASearchHitAfterAnUnansweredTap_OpensTheConversation()
    {
        HistoryServerDouble server = Server(Far, banner: false);
        TaskCompletionSource<RoomHistoryPage> answer = new();
        server.NextAround.Enqueue(answer.Task);
        TaskCompletionSource<RoomHistoryPage> window = new();
        server.Next.Enqueue(window.Task);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        vm.Navigation.IsCompactLayout = true;
        vm.Navigation.IsMobileConversationOpen = true;
        Tap(server, vm, banner: false);
        vm.Navigation.IsMobileConversationOpen = false;
        SidebarMessageHitViewModel hit = Assert.Single(await SidebarHitsAsync(server, vm, Far - 50).ConfigureAwait(true));
        TaskCompletionSource<TimelineEntryViewModel> shown = new();
        vm.MessageTimeline.ScrollToEntryRequested += e => shown.TrySetResult(e);

        hit.JumpCommand.Execute(null);
        answer.SetResult(server.Around(HistoryServerDouble.Room, server.All[Far].MessageId));
        window.SetResult(Window(server, Far - 50));
        _ = await shown.Task.ConfigureAwait(true);

        Assert.True(vm.Navigation.IsMobileConversationOpen);
        Assert.Equal(server.All[Far - 50].MessageId, Highlighted(vm));
    }

    [Fact]
    public async Task OnAPhone_ASearchHitOvertakenByAnother_OpensAndMovesNothing()
    {
        HistoryServerDouble server = Server(Far, banner: false);
        TaskCompletionSource<RoomHistoryPage> first = new();
        server.Next.Enqueue(first.Task);
        TaskCompletionSource<RoomHistoryPage> second = new();
        server.Next.Enqueue(second.Task);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        vm.Navigation.IsCompactLayout = true;
        vm.Navigation.IsMobileConversationOpen = false;
        IReadOnlyList<SidebarMessageHitViewModel> hits = await SidebarHitsAsync(server, vm, Far, Far - 50).ConfigureAwait(true);
        hits[0].JumpCommand.Execute(null);
        hits[1].JumpCommand.Execute(null);
        List<TimelineEntryViewModel> scrolledTo = Scrolls(vm);

        first.SetResult(Window(server, Far));

        Assert.False(vm.Navigation.IsMobileConversationOpen);
        Assert.Empty(scrolledTo);
        Assert.Equal(Guid.Empty, Highlighted(vm));

        TaskCompletionSource<TimelineEntryViewModel> shown = new();
        vm.MessageTimeline.ScrollToEntryRequested += e => shown.TrySetResult(e);
        second.SetResult(Window(server, Far - 50));
        _ = await shown.Task.ConfigureAwait(true);

        Assert.True(vm.Navigation.IsMobileConversationOpen);
        Assert.Equal(server.All[Far - 50].MessageId, Highlighted(vm));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AfterAJumpFromTheEnd_APushIsNotReadUntilTheReaderIsBack(bool search)
    {
        HistoryServerDouble server = Server(Far, banner: false);
        _ = server.Session.MarkReadAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        server.Session.ClearReceivedCalls();
        int toBottom = 0;
        vm.MessageTimeline.ScrollToBottomRequested += () => toBottom++;

        if (search)
        {
            await (await server.JumpAsync(vm, Far).ConfigureAwait(true)).ConfigureAwait(true);
        }
        else
        {
            Tap(server, vm, banner: false);
        }

        Assert.False(vm.MessageTimeline.IsAtBottom);
        ChatMessageItem pushed = HistoryServerDouble.Message(HistoryServerDouble.Room, Count);
        server.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(pushed);

        _ = await server.Session.DidNotReceiveWithAnyArgs().MarkReadAsync(default, default, default).ConfigureAwait(true);
        Assert.Equal(1, vm.MessageTimeline.FloatingNewMessageCount);
        Assert.Equal(s_loc.FormatNewMessagesPill(1), vm.MessageTimeline.FloatingNewMessagesText);
        Assert.Equal(0, toBottom);
        Assert.Equal(server.All[Far].MessageId, Highlighted(vm));

        vm.MessageTimeline.UpdateScrollAtBottom(true);

        _ = await server.Session.Received(1).MarkReadAsync(HistoryServerDouble.Room, pushed.RoomSeq, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ThePill_AfterAJumpWithNothingNew_LeadsToTheNewestAndIsGoneThere()
    {
        HistoryServerDouble server = Server(Far, banner: false);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Assert.False(vm.MessageTimeline.ShowsFloatingPill);

        Tap(server, vm, banner: false);

        Assert.True(vm.MessageTimeline.ShowsFloatingPill);
        Assert.Equal(s_loc.NewestMessagesPill, vm.MessageTimeline.FloatingNewMessagesText);
        await vm.MessageTimeline.ScrollToBottomCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.False(vm.MessageTimeline.ShowsFloatingPill);
    }

    [Fact]
    public async Task ScrollingUpWithoutAJump_ShowsNoPill()
    {
        HistoryServerDouble server = Server(Last - 10, banner: false);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Tap(server, vm, banner: false);
        // The jump stayed at the end; a later scroll up is the reader's own.
        vm.MessageTimeline.UpdateScrollAtBottom(true);

        vm.MessageTimeline.UpdateScrollAtBottom(false);

        // Within one screen of the end there is nothing to lead back from; further away there is.
        Assert.False(vm.MessageTimeline.ShowsFloatingPill);
        vm.MessageTimeline.UpdateScrollAtBottom(false, isFar: true);
        Assert.True(vm.MessageTimeline.ShowsFloatingPill);
        vm.MessageTimeline.UpdateScrollAtBottom(true);
        Assert.False(vm.MessageTimeline.ShowsFloatingPill);
    }

    [Fact]
    public async Task TheHighlight_StaysThroughAChangeOfTheRow_UntilAJumpElsewhere()
    {
        HistoryServerDouble server = Server(Far, banner: false);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Tap(server, vm, banner: false);
        MessageEntryViewModel before = Row(vm, server.All[Far].MessageId);

        server.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(server.All[Far] with { Body = "edited", IsEdited = true, ModSeq = 100_000 });

        MessageEntryViewModel after = Row(vm, server.All[Far].MessageId);
        Assert.NotSame(before, after);
        Assert.Equal(server.All[Far].MessageId, Highlighted(vm));

        Row(vm, server.All[Last].MessageId).JumpToQuoteCommand.Execute(null);
        Assert.Equal(server.All[Far].MessageId, Highlighted(vm));
        Row(vm, server.All[Last - 3].MessageId).JumpToQuoteCommand.Execute(null);

        Assert.Equal(server.All[Last - 20].MessageId, Highlighted(vm));
        Assert.False(after.IsHighlighted);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Tap_InACustomerConversationOrAnOverseenRoom_AsksAndSaysNothing(bool oversee, bool banner)
    {
        HistoryServerDouble server = Server(
            Far,
            banner,
            oversee,
            oversee ? null : new Func<ConversationRoomItem, ConversationRoomItem>(static room => room with { Section = WorkspaceSection.Omnichannel, ExternalChannel = ChannelKind.ZaloPersonal }));
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Tap(server, vm, banner);

        Assert.Empty(server.AskedAround);
        Assert.Equal(string.Empty, vm.ActionBanner.Text);
        Assert.Equal(Guid.Empty, Highlighted(vm));
    }

    // The newest message quotes the target; a second, older quote of another held one serves as the next tap.
    private static HistoryServerDouble Server(
        int target,
        bool banner,
        bool oversee = false,
        Func<ConversationRoomItem, ConversationRoomItem>? shape = null)
    {
        Guid targetId = HistoryServerDouble.Message(HistoryServerDouble.Room, target).MessageId;
        HistoryServerDouble server = new(
            ConversationKind.Direct,
            oversee,
            Count,
            room =>
            {
                ConversationRoomItem shaped = shape?.Invoke(room) ?? room;
                return banner ? shaped with { PinnedMessageId = targetId, PinnedMessagePreview = "pinned" } : shaped;
            });
        server.All[Last] = server.All[Last] with { QuoteReply = new QuoteReplyPreview(targetId, "Anna", "quoted") };
        server.All[Last - 3] = server.All[Last - 3] with { QuoteReply = new QuoteReplyPreview(server.All[Last - 20].MessageId, "Anna", "quoted") };
        return server;
    }

    private static void Tap(HistoryServerDouble server, WorkspaceViewModel vm, bool banner)
    {
        if (banner)
        {
            vm.MessageTimeline.JumpToPinnedMessageCommand.Execute(null);
        }
        else
        {
            Row(vm, server.All[Last].MessageId).JumpToQuoteCommand.Execute(null);
        }
    }

    private static RoomHistoryPage Window(HistoryServerDouble server, int index)
        => new(OpStatus.Ok, true, server.All.GetRange(index - 30, 37));

    private static async Task<IReadOnlyList<SidebarMessageHitViewModel>> SidebarHitsAsync(
        HistoryServerDouble server,
        WorkspaceViewModel vm,
        params int[] indexes)
    {
        _ = server.Session.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult(new MessageSearchPage(OpStatus.Ok, [.. indexes.Select(i => server.All[i])])));
        vm.ConversationList.MessageSearch.SetQuery("older");
        server.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await vm.ConversationList.MessageSearch.Settled.ConfigureAwait(true);
        return vm.ConversationList.MessageSearch.Results;
    }

    private static Task<RoomHistoryPage> Answer(Failure failure) => failure switch
    {
        Failure.RateLimited => Task.FromResult(new RoomHistoryPage(OpStatus.RateLimited, false, [])),
        Failure.Fault => Task.FromResult(new RoomHistoryPage(OpStatus.Fault, false, [])),
        Failure.Thrown => Task.FromException<RoomHistoryPage>(new InvalidOperationException("refused")),
        Failure.TimedOut => Task.FromException<RoomHistoryPage>(new TimeoutException()),
        Failure.NoSuchMessage or _ => Task.FromResult(new RoomHistoryPage(OpStatus.Ok, false, [])),
    };

    private static List<TimelineEntryViewModel> Scrolls(WorkspaceViewModel vm)
    {
        List<TimelineEntryViewModel> scrolledTo = [];
        vm.MessageTimeline.ScrollToEntryRequested += scrolledTo.Add;
        return scrolledTo;
    }

    private static MessageEntryViewModel Row(WorkspaceViewModel vm, Guid messageId)
        => vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == messageId);

    private static Guid Highlighted(WorkspaceViewModel vm)
        => vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Where(static m => m.IsHighlighted).Select(static m => m.MessageId).SingleOrDefault();
}
