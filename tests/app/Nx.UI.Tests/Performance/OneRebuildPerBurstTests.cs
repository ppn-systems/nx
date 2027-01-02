// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.Timeline;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Performance;

/// <summary>What arrives together is shown by one rebuild, and work already done on a text is not done again.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2012:Use ValueTasks correctly", Justification = "NSubstitute arranges Task-returning calls.")]
public sealed class OneRebuildPerBurstTests
{
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-000000000003");

    [Fact]
    public async Task HundredMessagesIntoAnOpenRoom_BuildItsRowsOnce_InOrder()
    {
        QueuedUIDispatcher ui = new();
        List<ArrivedMessage> told = [];
        SectionScene scene = new(2, 0, 500, ui, arrived: told.Add);
        scene.Rooms[0] = scene.Rooms[0] with { NotifyLevel = NotifyLevel.All };
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        Guid open = SectionScene.InternalId(0);
        int builds = 0;
        int scrolls = 0;
        workspace.MessageTimeline.RowsBuilt += () => builds++;
        workspace.MessageTimeline.ScrollToBottomRequested += () => scrolls++;

        List<Guid> pushed = [.. Enumerable.Range(0, 100).Select(i => Push(scene, Message(open, 501 + i, $"mới {i}")))];
        ui.RunAll();

        Assert.Equal(1, builds);
        Assert.Equal(scene.PageOf(open).Select(static m => m.MessageId).Concat(pushed), Rows(workspace).Select(static r => r.MessageId));
        Assert.True(scrolls > 0);
        // Each message is still told on its own, for the notification and its sound.
        Assert.Equal(pushed, told.Select(static a => a.MessageId));
        // As before: the first is marked at once, the rest together after the pause.
        _ = await scene.Session.Received().MarkReadAsync(open, 501, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        scene.Time.Advance(TimeSpan.FromSeconds(10));
        ui.RunAll();
        _ = await scene.Session.Received().MarkReadAsync(open, 600, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ABurstBelowAReaderScrolledUp_CountsEachMessage_WithTheUnreadLineAboveTheFirst()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        scene.Rooms[0] = scene.Rooms[0] with { LastSeq = 5, LastReadSeq = 5 };
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        Guid open = SectionScene.InternalId(0);
        workspace.MessageTimeline.UpdateScrollAtBottom(false);
        int scrolls = 0;
        workspace.MessageTimeline.ScrollToBottomRequested += () => scrolls++;

        List<Guid> pushed = [.. Enumerable.Range(0, 3).Select(i => Push(scene, Message(open, 6 + i, $"mới {i}")))];
        ui.RunAll();

        Assert.Equal(3, workspace.MessageTimeline.FloatingNewMessageCount);
        Assert.Equal(0, scrolls);
        List<TimelineEntryViewModel> entries = [.. workspace.MessageTimeline.TimelineEntries];
        int line = entries.FindIndex(static e => e is UnreadDividerEntryViewModel);
        Assert.Equal(pushed[0], Assert.IsType<MessageEntryViewModel>(entries[line + 1]).MessageId);
    }

    [Fact]
    public async Task ARecall_IsGoneFromTheRowsInThePassOfItsPush()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        ChatMessageItem recalled = scene.PageOf(SectionScene.InternalId(0))[2];

        _ = Push(scene, recalled with { IsRecalled = true, Body = string.Empty, ModSeq = 20 });
        ui.RunAll();

        Assert.True(Rows(workspace)[2].IsRecalled);
    }

    [Fact]
    public async Task WhatTheMemberSends_ShowsAtOnce_AlsoWithPushesWaiting()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        workspace.MessageComposer.ComposerText = "của tôi";
        int shown = 0;

        _ = Push(scene, Message(SectionScene.InternalId(0), 6, "mới"));
        ui.Post(() =>
        {
            _ = workspace.MessageComposer.SendMessageCommand.ExecuteAsync(null);
            shown = Rows(workspace).Length;
        });
        ui.RunAll();

        Assert.Equal(7, shown);
    }

    [Fact]
    public async Task AJumpRightAfterAPush_FindsItsRow()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        Guid open = SectionScene.InternalId(0);
        ChatMessageItem arriving = Message(open, 6, "tin đến");
        scene.Change(open, 4, m => m with { QuoteReply = new QuoteReplyPreview(arriving.MessageId, "Đồng nghiệp", "tin đến") });
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        List<TimelineEntryViewModel> scrolledTo = [];
        workspace.MessageTimeline.ScrollToEntryRequested += scrolledTo.Add;

        _ = Push(scene, arriving);
        ui.Post(() => Rows(workspace)[4].JumpToQuoteCommand.Execute(null));
        ui.RunAll();

        Assert.Equal(arriving.MessageId, Assert.IsType<MessageEntryViewModel>(Assert.Single(scrolledTo)).MessageId);
        _ = await scene.Session.Search.DidNotReceive().LoadRoomHistoryAroundAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ARowPrependedByAPush_IsThereWhenTheViewIsAskedToKeepItsPlace()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        ChatMessageItem older = Message(SectionScene.InternalId(0), -1, "tin cũ") with { CreatedAtUtc = SectionScene.Now.AddHours(-2) };
        List<bool> there = [];
        workspace.MessageTimeline.ScrollToEntryRequested += _ => there.Add(Rows(workspace).Any(r => r.MessageId == older.MessageId));

        _ = Push(scene, older);
        ui.RunAll();

        Assert.True(Assert.Single(there));
    }

    [Fact]
    public async Task APageThatShowsNothingNew_IsStillSeenAsSuch_WithAPushWaiting()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        Guid open = SectionScene.InternalId(0);
        IReadOnlyList<ChatMessageItem> held = [.. Enumerable.Range(1000, 5).Select(seq => Message(open, seq, $"tin {seq}"))];
        _ = scene.Session.LoadCachedMessagesAsync(open, Arg.Any<CancellationToken>()).Returns(Task.FromResult(held));
        _ = scene.Session.LoadMessagesAsync(open, Arg.Any<CancellationToken>()).Returns(Task.FromResult(held));
        int asked = 0;
        _ = scene.Session.Search.LoadRoomHistoryAsync(open, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                asked++;
                return Task.FromResult(new RoomHistoryPage(OpStatus.Ok, true, []));
            });
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        Task loading = Task.CompletedTask;

        _ = Push(scene, Message(open, 1005, "mới"));
        ui.Post(() => loading = workspace.MessageTimeline.History.LoadNearTopAsync());
        ui.RunAll();
        await loading.ConfigureAwait(true);

        // A page with nothing to show is followed by the next; the pushed row is not what the page brought.
        Assert.Equal(ConversationHistoryViewModel.EmptyPageLimit, asked);
    }

    [Fact]
    public async Task AnOlderPage_WithAPushWaiting_KeepsTheReadersPlace_AndIsTakenAsBringingMessages()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        Guid open = SectionScene.InternalId(0);
        IReadOnlyList<ChatMessageItem> held = [.. Enumerable.Range(1000, 5).Select(seq => Message(open, seq, $"tin {seq}"))];
        _ = scene.Session.LoadCachedMessagesAsync(open, Arg.Any<CancellationToken>()).Returns(Task.FromResult(held));
        _ = scene.Session.LoadMessagesAsync(open, Arg.Any<CancellationToken>()).Returns(Task.FromResult(held));
        ChatMessageItem older = Message(open, 999, "tin cũ hơn");
        int asked = 0;
        _ = scene.Session.Search.LoadRoomHistoryAsync(open, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new RoomHistoryPage(OpStatus.Ok, true, ++asked == 1 ? [older] : [])));
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        List<bool> there = [];
        workspace.MessageTimeline.PlaceKeepingRequested += (_, change) =>
        {
            there.Add(Rows(workspace).Any(r => r.MessageId == older.MessageId));
            change();
        };
        Task loading = Task.CompletedTask;

        _ = Push(scene, Message(open, 1005, "mới"));
        ui.Post(() => loading = workspace.MessageTimeline.History.LoadNearTopAsync());
        ui.RunAll();
        await loading.ConfigureAwait(true);

        Assert.Equal(1, asked);
        // The page goes in while the reader's place is held, not before.
        Assert.False(Assert.Single(there));
        Assert.Contains(Rows(workspace), r => r.MessageId == older.MessageId);
    }

    [Fact]
    public async Task APushAfterAPollAnswer_InOnePass_StillKeepsTheReadersPlace()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        Guid open = SectionScene.InternalId(0);
        PollItem poll = new() { Options = ["a", "b"], Counts = [0, 0] };
        scene.Change(open, 1, m => m with { Poll = poll });
        ChatMessageItem asked = scene.PageOf(open)[1];
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        int builds = 0;
        int kept = 0;
        workspace.MessageTimeline.RowsBuilt += () => builds++;
        workspace.MessageTimeline.PlaceKeepingRequested += (_, change) =>
        {
            kept++;
            change();
        };

        scene.Session.Polls.PollChanged += Raise.Event<Action<Guid, Guid, PollItem>>(open, asked.MessageId, poll with { Version = 9 });
        _ = Push(scene, Message(open, 6, "mới"));
        ui.RunAll();

        Assert.Equal((1, 1), (builds, kept));
    }

    [Fact]
    public async Task ARebuildStillWaiting_IsNotRunOnceTheWorkspaceIsClosed()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        int builds = 0;
        workspace.MessageTimeline.RowsBuilt += () => builds++;

        _ = Push(scene, Message(SectionScene.InternalId(0), 6, "mới"));
        ui.Post(() => _ = scene.DisposeAsync().AsTask());
        ui.RunAll();

        Assert.Equal(0, builds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARoomTakenAway_LeavesNoMessageOfItsOwnBehindTheTimeline(bool leftForASectionWithNoRoomFirst)
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(1, 0, 5, ui);
        Guid open = SectionScene.InternalId(0);
        // New objects at each read, so that only the workspace holds the ones it is given.
        List<WeakReference> given = [];
        _ = scene.Session.LoadCachedMessagesAsync(open, Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(Read(open, given)));
        _ = scene.Session.LoadMessagesAsync(open, Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(Read(open, given)));
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        Assert.NotEmpty(given);
        if (leftForASectionWithNoRoomFirst)
        {
            // The rows go without the room being closed.
            await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            ui.RunAll();
            Assert.Empty(workspace.MessageTimeline.TimelineEntries);
        }

        scene.Rooms.Clear();
        scene.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(open, false);
        ui.RunAll();
        // The substitute keeps what it was asked about, each message it was asked to name too.
        scene.Session.ClearReceivedCalls();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.Empty(workspace.MessageTimeline.TimelineEntries);
        Assert.DoesNotContain(given, static m => m.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IReadOnlyList<ChatMessageItem> Read(Guid room, List<WeakReference> given)
    {
        ChatMessageItem[] page = [.. Enumerable.Range(1, 3).Select(seq => Message(room, seq, $"riêng {seq}"))];
        given.AddRange(page.Select(static m => new WeakReference(m)));
        return page;
    }

    [Fact]
    public async Task AHundredCustomerPushes_RefreshTheListOnce()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(1, 500, 3, ui);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        int refreshes = 0;
        workspace.ConversationList.Refreshed += () => refreshes++;

        for (int i = 0; i < 100; i++)
        {
            ConversationRoomItem pushed = scene.Rooms[1 + i] with { LastActivityAtUtc = SectionScene.Now.AddSeconds(i) };
            scene.Session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(pushed);
        }

        ui.RunAll();

        Assert.Equal(1, refreshes);
    }

    [Fact]
    public async Task OpeningARoom_WhoseMembersAreThoseItHad_BuildsItsRowsOnce()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 50, ui);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        int builds = 0;
        workspace.MessageTimeline.RowsBuilt += () => builds++;

        await workspace.SelectRoomAsync(SectionScene.InternalId(1)).ConfigureAwait(true);
        ui.RunAll();

        Assert.Equal(1, builds);
        Assert.Equal(50, Rows(workspace).Length);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("picture")]
    [InlineData("membership")]
    [InlineData("leader")]
    public async Task OpeningARoom_WhoseMembersChanged_BuildsItsRowsAgain(string change)
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        Guid other = SectionScene.InternalId(1);
        ConversationMemberItem peer = Member("An");
        ConversationMemberItem now = change switch
        {
            "name" => peer with { DisplayName = "Bình" },
            "picture" => peer with { AvatarObjectId = Guid.CreateVersion7() },
            "leader" => peer with { Role = RoomMemberRole.Moderator },
            _ => peer with { MemberId = Guid.CreateVersion7() },
        };
        scene.Rooms[1] = scene.Rooms[1] with { HighlightAdminMessages = true };
        _ = scene.Session.LoadCachedMembersAsync(other, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([peer]));
        _ = scene.Session.LoadMembersAsync(other, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([now]));
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        int builds = 0;
        workspace.MessageTimeline.RowsBuilt += () => builds++;

        await workspace.SelectRoomAsync(other).ConfigureAwait(true);

        // One from what the disk held, one for what the server says of the members.
        Assert.Equal(2, builds);
    }

    [Fact]
    public async Task OpeningARoom_WhoseServerPageDiffersFromTheDisk_ShowsTheServerPage()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        Guid other = SectionScene.InternalId(1);
        IReadOnlyList<ChatMessageItem> server = [.. scene.PageOf(other), Message(other, 6, "tin mới trên máy chủ")];
        _ = scene.Session.LoadMessagesAsync(other, Arg.Any<CancellationToken>()).Returns(Task.FromResult(server));
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);

        await workspace.SelectRoomAsync(other).ConfigureAwait(true);

        Assert.Equal(server.Select(static m => m.MessageId), Rows(workspace).Select(static r => r.MessageId));
    }

    [Fact]
    public async Task OpeningTheRoomShownAlready_BuildsItsRowsAgain()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        int builds = 0;
        workspace.MessageTimeline.RowsBuilt += () => builds++;

        await workspace.SelectRoomAsync(SectionScene.InternalId(0)).ConfigureAwait(true);

        Assert.Equal(1, builds);
    }

    [Fact]
    public async Task AnEmptyRoom_OpenedFromAnotherEmptyOne_ShowsItsOwnRows()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        Guid other = SectionScene.InternalId(1);
        Empty(scene, SectionScene.InternalId(0));
        Empty(scene, other);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);

        await workspace.SelectRoomAsync(other).ConfigureAwait(true);

        Assert.Equal(scene.Rooms[1].Title, Welcome(workspace).Title);
    }

    private static GroupWelcomeEntryViewModel Welcome(WorkspaceViewModel workspace)
        => Assert.IsType<GroupWelcomeEntryViewModel>(Assert.Single(workspace.MessageTimeline.TimelineEntries));

    [Fact]
    public async Task AnEmptyRoom_TakenAwayAndGivenBack_ShowsItsRowsAgain()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(1, 0, 5, ui);
        Guid empty = SectionScene.InternalId(0);
        Empty(scene, empty);
        ConversationRoomItem room = scene.Rooms[0];
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);

        scene.Rooms.Clear();
        scene.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(empty, false);
        ui.RunAll();
        Assert.Empty(workspace.MessageTimeline.TimelineEntries);
        IReadOnlyList<ConversationRoomItem> given = [room];
        scene.Session.RoomPreferences.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(given);
        ui.RunAll();
        await workspace.SelectRoomAsync(empty).ConfigureAwait(true);

        // Before any posted rebuild: the opening itself shows them.
        Assert.Equal(room.Title, Welcome(workspace).Title);
    }

    private static void Empty(SectionScene scene, Guid room)
    {
        _ = scene.Session.LoadCachedMessagesAsync(room, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = scene.Session.LoadMessagesAsync(room, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
    }

    [Fact]
    public async Task ReadReceiptsThatArriveTogether_BuildTheRowsOnce()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        Guid open = SectionScene.InternalId(0);
        scene.Change(open, 4, static m => m with { IsMine = true });
        _ = scene.Session.Presence.LoadReadStatesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new RoomReadReceiptSummary(true, false, new Dictionary<Guid, long>(), [])));
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        int builds = 0;
        workspace.MessageTimeline.RowsBuilt += () => builds++;

        for (int i = 0; i < 3; i++)
        {
            scene.Session.Presence.ReadReceived += Raise.Event<Action<Guid, Guid, long>>(open, Guid.CreateVersion7(), 5L);
        }

        ui.RunAll();

        Assert.Equal(1, builds);
    }

    [Fact]
    public async Task ACustomerConversation_HighlightsAColleagueByTheNameTheyHaveNow()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(1, 1, 5, ui);
        Guid customer = SectionScene.CustomerId(0);
        scene.Change(customer, 2, static m => m with { Body = "nhờ @trần bình xem" });
        ConversationMemberItem[] members = [Member("An")];
        _ = scene.Session.LoadMembersAsync(customer, Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<IReadOnlyList<ConversationMemberItem>>([.. members]));
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        workspace.Navigation.ActiveSection = WorkspaceSection.Omnichannel;
        await workspace.SelectRoomAsync(customer).ConfigureAwait(true);
        ui.RunAll();
        // A name nobody has is taken as far as its first space.
        Assert.Equal("@trần", Mention(workspace));

        members[0] = members[0] with { DisplayName = "trần bình" };
        IMemberNameWorkspaceSession names = scene.Session;
        _ = names.WithMemberName(Arg.Any<ConversationMemberItem>()).Returns(members[0]);
        names.MemberNamesChanged += Raise.Event<Action>();
        ui.RunAll();

        Assert.Equal("@trần bình", Mention(workspace));
    }

    private static string Mention(WorkspaceViewModel workspace)
        => Assert.Single(Rows(workspace)[2].Model.Content.BodySpans, static s => s.Kind == MessageTextSpanKind.Mention).Text;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARenamedMember_ChangesInTheMentionsOnScreen(bool namesLearnt)
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        Guid open = SectionScene.InternalId(0);
        // Mentioned only: no message of the room is by this member.
        scene.Change(open, 2, static m => m with { Body = "chào @Bình nhé", MentionedMemberIds = [s_member] });
        ConversationMemberItem[] members = [Member("An") with { MemberId = s_member }];
        _ = scene.Session.LoadCachedMembersAsync(open, Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<IReadOnlyList<ConversationMemberItem>>([.. members]));
        _ = scene.Session.LoadMembersAsync(open, Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<IReadOnlyList<ConversationMemberItem>>([.. members]));
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        Assert.DoesNotContain(Rows(workspace)[2].Model.Content.BodySpans, static s => s.Kind == MessageTextSpanKind.Mention);

        members[0] = members[0] with { DisplayName = "Bình" };
        if (namesLearnt)
        {
            IMemberNameWorkspaceSession names = scene.Session;
            _ = names.WithMemberName(Arg.Any<ConversationMemberItem>()).Returns(members[0]);
            names.MemberNamesChanged += Raise.Event<Action>();
        }
        else
        {
            _ = Push(scene, Message(open, 6, "An đổi tên") with { IsSystem = true });
        }

        ui.RunAll();
        // A room event has the members read again after a short wait.
        TaskCompletionSource read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        workspace.MessageTimeline.RowsBuilt += () => read.TrySetResult();
        if (!namesLearnt)
        {
            scene.Time.Advance(TimeSpan.FromSeconds(2));
            await read.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        }

        Assert.Equal("@Bình", Assert.Single(Rows(workspace)[2].Model.Content.BodySpans, static s => s.Kind == MessageTextSpanKind.Mention).Text);
    }

    [Fact]
    public async Task ARowBuiltAgain_KeepsTheTokensOfItsBody_UntilTheBodyChanges()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        ChatMessageItem held = scene.PageOf(SectionScene.InternalId(0))[2];
        MessageEntryViewModel before = Rows(workspace)[2];

        _ = Push(scene, held with { IsPinned = true, ModSeq = 20 });
        ui.RunAll();
        MessageEntryViewModel pinned = Rows(workspace)[2];
        _ = Push(scene, held with { IsPinned = true, IsEdited = true, Body = "tin đã sửa", ModSeq = 21 });
        ui.RunAll();

        Assert.NotSame(before, pinned);
        Assert.Same(before.Model.Content.BodySpans, pinned.Model.Content.BodySpans);
        Assert.Equal("tin đã sửa", Assert.Single(Rows(workspace)[2].Model.Content.BodySpans).Text);
    }

    [Fact]
    public async Task APollAnswered_WaitsForThePass_AndKeepsTheReadersPlace()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        Guid open = SectionScene.InternalId(0);
        PollItem poll = new() { Options = ["a", "b"], Counts = [0, 0] };
        scene.Change(open, 1, m => m with { Poll = poll });
        scene.Change(open, 2, m => m with { Poll = poll });
        IReadOnlyList<ChatMessageItem> page = scene.PageOf(open);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        int builds = 0;
        int kept = 0;
        workspace.MessageTimeline.RowsBuilt += () => builds++;
        workspace.MessageTimeline.PlaceKeepingRequested += (_, change) =>
        {
            kept++;
            change();
        };

        foreach (ChatMessageItem asked in new[] { page[1], page[2] })
        {
            scene.Session.Polls.PollChanged += Raise.Event<Action<Guid, Guid, PollItem>>(open, asked.MessageId, poll with { Version = 9 });
        }

        ui.RunAll();

        Assert.Equal((1, 1), (builds, kept));
    }

    [Theory]
    [InlineData("desktop drawer")]
    [InlineData("phone screen")]
    [InlineData("layout")]
    [InlineData("first page")]
    public async Task ALinkThatArrivedWhileNothingShowedLinks_IsListedOnceSomethingDoes(string opened)
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(2, 0, 5, ui);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);
        WorkspaceNavigationViewModel navigation = workspace.Navigation;
        DetailsDrawerViewModel drawer = workspace.Room.DetailsDrawer;
        (navigation.IsCompactLayout, navigation.IsDetailsPaneOpen, navigation.IsMobileDetailsOpen) = opened switch
        {
            "phone screen" => (true, false, false),
            // Open on a wide window, not yet on a phone screen.
            "layout" => (true, true, false),
            "first page" => (false, true, false),
            _ => (false, false, false),
        };
        if (opened == "first page")
        {
            drawer.OpenFilesCommand.Execute(null);
        }

        _ = Push(scene, Message(SectionScene.InternalId(0), 6, "xem https://vi-du.test/a"));
        ui.RunAll();
        Assert.Empty(workspace.MessageTimeline.SharedMedia.Links);

        switch (opened)
        {
            case "desktop drawer":
                navigation.IsDetailsPaneOpen = true;
                break;
            case "phone screen":
                navigation.IsMobileDetailsOpen = true;
                break;
            case "layout":
                navigation.IsCompactLayout = false;
                break;
            default:
                drawer.SubPane = DetailsSubPane.Overview;
                break;
        }

        Assert.Equal("https://vi-du.test/a", Assert.Single(workspace.MessageTimeline.SharedMedia.Links).FileName);
    }

    [Fact]
    public async Task TheNextLetterOfASearch_FoldsNoTitleOrPreviewAgain()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(500, 0, 1, ui);
        string preview = string.Concat(Enumerable.Repeat("Nguyễn Đặng Thị Hường ", 100));
        for (int i = 0; i < scene.Rooms.Count; i++)
        {
            scene.Rooms[i] = scene.Rooms[i] with { LastMessagePreview = preview + i };
        }

        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        WorkspaceViewModel workspace = await OpenAsync(scene, ui).ConfigureAwait(true);

        long first = Allocated(() => workspace.ConversationList.SearchQuery = "zz");
        long next = Allocated(() => workspace.ConversationList.SearchQuery = "zzz");

        // Folding 500 previews of 2200 letters takes several megabytes; reading what was kept takes nearly nothing.
        Assert.True(first > 4_000_000, $"first {first}");
        Assert.True(next < first / 4, $"first {first}, next {next}");
    }

    private static long Allocated(Action work)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        work();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static readonly Guid s_member = Guid.Parse("01930000-0000-7000-8000-0000000000e7");

    private static ConversationMemberItem Member(string name)
        => new() { MemberId = s_peer, DisplayName = name, Role = RoomMemberRole.Member };

    private static async Task<WorkspaceViewModel> OpenAsync(SectionScene scene, QueuedUIDispatcher ui)
    {
        await scene.Workspace.InitializeAsync().ConfigureAwait(true);
        ui.RunAll();
        Assert.Equal(SectionScene.InternalId(0), scene.Workspace.Room.ActiveRoomId);
        return scene.Workspace;
    }

    private static MessageEntryViewModel[] Rows(WorkspaceViewModel workspace)
        => [.. workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];

    private static ChatMessageItem Message(Guid room, long seq, string body)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = room,
            RoomSeq = seq,
            ModSeq = seq,
            SenderId = s_peer,
            SenderName = "Đồng nghiệp",
            Body = body,
            CreatedAtUtc = SectionScene.Now,
        };

    private static Guid Push(SectionScene scene, ChatMessageItem message)
    {
        scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(message);
        return message.MessageId;
    }
}
