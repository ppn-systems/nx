// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Oversee;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Identity.Members;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>Internal messages carry the sender's real name, looked up by the sender id.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources; sessions and view models are disposed via await using.")]
public sealed class MemberNameTests
{
    private const string Placeholder = "Đồng nghiệp";
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000a001");
    private static readonly Guid s_lan = SessionHarness.Other;
    private static readonly Guid s_minh = Guid.Parse("01930000-0000-7000-8000-00000000a0b2");
    private static readonly Guid s_stranger = Guid.Parse("01930000-0000-7000-8000-00000000a0e1");

    [Fact]
    public async Task SyncedMessage_SearchHit_MessageWindow_AndOverseePage_CarryTheName()
    {
        SessionHarness h = new([]);
        await using ConfiguredAsyncDisposable scope = h.ConfigureAwait(true);
        Directory(h);
        ChatMessageSnapshot sent = Snapshot(1, s_lan);
        _ = h.Socket.Messages.SyncRoomAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new SyncRoomOutcome(OpStatus.Ok, false, [sent]));
        _ = h.Socket.Messages.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default, default)
            .ReturnsForAnyArgs((OpStatus.Ok, (IReadOnlyList<ChatMessageSnapshot>)[sent]));
        _ = h.Socket.Messages.GetRoomHistoryAsync(default, default, default, default)
            .ReturnsForAnyArgs(new RoomHistoryOutcome(OpStatus.Ok, false, [sent]));
        _ = h.Socket.Oversee.ReadOverseeRoomHistoryAsync(default, default, default, default)
            .ReturnsForAnyArgs(new OverseeHistoryOutcome(OpStatus.Ok, false, [sent]));

        // Search does not follow later renames, so it waits for the names; after it they are known.
        Assert.Equal("Lan", Assert.Single((await h.Session.Search.SearchRoomMessagesAsync(s_room, "noi").ConfigureAwait(true)).Messages).SenderName);
        Assert.Equal("Lan", Assert.Single(await h.Session.LoadMessagesAsync(s_room).ConfigureAwait(true)).SenderName);
        Assert.Equal("Lan", Assert.Single((await h.Session.Search.LoadRoomHistoryAsync(s_room, 21, 40).ConfigureAwait(true)).Messages).SenderName);
        Assert.Equal("Lan", Assert.Single((await h.Session.Oversee.ReadHistoryAsync(s_room, 0).ConfigureAwait(true)).Messages).SenderName);
    }

    [Fact]
    public async Task HistoryClearedLine_NamesWhoDidIt()
    {
        SessionHarness h = new([]);
        await using ConfiguredAsyncDisposable scope = h.ConfigureAwait(true);
        Directory(h);
        ChatMessageSnapshot line = Snapshot(1, s_lan) with { Kind = MessageKind.System, Body = RoomSystemEventCodes.HistoryCleared };
        _ = h.Socket.Messages.SyncRoomAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new SyncRoomOutcome(OpStatus.Ok, false, [line]));
        _ = await h.Session.MemberDirectory.SearchOrganizationMembersAsync(string.Empty).ConfigureAwait(true);

        ChatMessageItem shown = Assert.Single(await h.Session.LoadMessagesAsync(s_room).ConfigureAwait(true));

        Assert.Equal(new LocalizationService().Format("SystemEventHistoryCleared", "Lan"), shown.Body);
    }

    /// <summary>Nothing else need have asked for the name: the line may be the only message of that member left.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoryClearedLine_AsksForTheNameItself(bool pushed)
    {
        SessionHarness h = new([]);
        await using ConfiguredAsyncDisposable scope = h.ConfigureAwait(true);
        Directory(h);
        ChatMessageSnapshot line = Snapshot(1, s_lan) with { Kind = MessageKind.System, Body = RoomSystemEventCodes.HistoryCleared };
        _ = h.Socket.Messages.SyncRoomAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new SyncRoomOutcome(OpStatus.Ok, false, [line]));
        List<ChatMessageItem> shown = [];
        h.Session.MessageReceived += shown.Add;
        Task named = NamesChanged(h.Session);

        if (pushed)
        {
            h.PushTimeline(Push(line));
        }
        else
        {
            shown.AddRange(await h.Session.LoadMessagesAsync(s_room).ConfigureAwait(true));
        }

        await named.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Equal(new LocalizationService().Format("SystemEventHistoryCleared", "Lan"), h.Session.WithMemberName(Assert.Single(shown)).Body);
    }

    [Fact]
    public async Task OfflineStart_StoredPlaceholder_ShowsTheRememberedName_AlsoOfAMemberWhoLeft()
    {
        LoggedWorkspaceStore store = new() { OutlivesSessions = true };
        await store.UpsertMessagesAsync(s_room, [new StoredMessage(Stored(1, s_lan), 1)]).ConfigureAwait(true);
        SessionHarness earlier = new([], store: store);
        await using (earlier.ConfigureAwait(true))
        {
            Directory(earlier);
            _ = await earlier.Session.MemberDirectory.SearchOrganizationMembersAsync(string.Empty).ConfigureAwait(true);
        }

        // The next run: the member has left and the server cannot be reached.
        SessionHarness h = new([], store: store);
        await using ConfiguredAsyncDisposable scope = h.ConfigureAwait(true);
        _ = h.Socket.Members.DirectoryPageAsync().ThrowsAsync(new InvalidOperationException("offline"));

        ChatMessageItem shown = Assert.Single(await h.Session.LoadCachedMessagesAsync(s_room).ConfigureAwait(true));

        Assert.Equal("Lan", shown.SenderName);
        Assert.Equal(Placeholder, Assert.Single(await store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true)).SenderName);
    }

    [Fact]
    public async Task OfflineStart_WithNothingRemembered_TakesTheNameFromTheCachedRoomMembers()
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        await store.UpsertMessagesAsync(s_room, [new StoredMessage(Stored(1, s_lan), 1)]).ConfigureAwait(true);
        await store.ReplaceMembersAsync(s_room, [Member(s_lan, "Lan")]).ConfigureAwait(true);
        SessionHarness h = new([], store: store);
        await using ConfiguredAsyncDisposable scope = h.ConfigureAwait(true);
        _ = h.Socket.Members.DirectoryPageAsync().ThrowsAsync(new InvalidOperationException("offline"));
        ChatMessageItem stored = Assert.Single(await h.Session.LoadCachedMessagesAsync(s_room).ConfigureAwait(true));

        _ = await h.Session.LoadCachedMembersAsync(s_room).ConfigureAwait(true);

        Assert.Equal("Lan", h.Session.WithMemberName(stored).SenderName);
    }

    [Fact]
    public async Task Push_IsShownBeforeTheDirectoryAnswers_ThenRowPreviewAndQuoteTakeTheName()
    {
        SessionHarness h = new([], store: await StoreWithRoomAsync().ConfigureAwait(true));
        TaskCompletionSource<MemberSearchSnapshot> directory = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = h.Socket.Members.DirectoryPageAsync().Returns(directory.Task);
        QueuedUIDispatcher ui = new();
        WorkspaceViewModel vm = ViewModel(h.Session, ui, []);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await vm.InitializeAsync().ConfigureAwait(true);
        ChatMessageSnapshot first = Snapshot(1, s_lan);

        h.PushTimeline(Push(first));
        h.PushTimeline(Push(Snapshot(2, s_minh) with { ReplyToMessageId = first.MessageId }));
        ui.RunAll();

        MessageEntryViewModel[] rows = [.. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
        Assert.Equal(2, rows.Length);
        Assert.StartsWith(Placeholder, rows[1].QuoteAuthor, StringComparison.Ordinal);

        Task named = NamesChanged(h.Session);
        directory.SetResult(NameDirectory.Page(Members()));
        await named.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        ui.RunAll();

        rows = [.. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
        Assert.Equal(["Lan", "Minh"], rows.Select(static r => r.SenderName));
        Assert.Equal("Lan", rows[1].QuoteAuthor);
        Assert.Equal("Minh: ", vm.ConversationList.Conversations.Single(c => c.RoomId == s_room).PreviewPrefix);
    }

    [Fact]
    public async Task NewMessageNotification_CarriesTheName()
    {
        SessionHarness h = new([], store: await StoreWithRoomAsync().ConfigureAwait(true));
        Directory(h);
        List<string> notified = [];
        QueuedUIDispatcher ui = new();
        WorkspaceViewModel vm = ViewModel(h.Session, ui, notified);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await vm.InitializeAsync().ConfigureAwait(true);
        _ = await h.Session.MemberDirectory.SearchOrganizationMembersAsync(string.Empty).ConfigureAwait(true);

        ui.RunAll();
        h.PushTimeline(Push(Snapshot(5, s_lan) with { MentionAll = true }));
        ui.RunAll();

        Assert.Equal(["Lan"], notified);
    }

    [Fact]
    public async Task UnknownSenders_CauseOneDirectoryRequest_AndAnUnlistedOneNoFurtherRequest()
    {
        SessionHarness h = new([]);
        await using ConfiguredAsyncDisposable scope = h.ConfigureAwait(true);
        TaskCompletionSource<MemberSearchSnapshot> directory = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = h.Socket.Members.DirectoryPageAsync().Returns(info => Signal(requested, directory.Task));
        List<ChatMessageItem> received = [];
        h.Session.MessageReceived += received.Add;
        Guid[] senders = [s_lan, s_minh, s_stranger, s_lan, s_stranger];
        for (int i = 0; i < senders.Length; i++)
        {
            h.PushTimeline(Push(Snapshot(i + 1, senders[i])));
        }

        await requested.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        Task named = NamesChanged(h.Session);
        directory.SetResult(NameDirectory.Page(Members()));
        await named.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        h.PushTimeline(Push(Snapshot(6, s_stranger)));
        h.PushTimeline(Push(Snapshot(7, s_lan)));

        _ = await h.Socket.Members.Received(1).DirectoryPageAsync().ConfigureAwait(true);
        Assert.Equal("Lan", received[^1].SenderName);
        Assert.StartsWith(Placeholder, h.Session.WithMemberName(received[^2]).SenderName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DirectoryNotAnswering_ARoomOpensAtOnce_AndItsRowsAreNamedWhenItAnswers()
    {
        SessionHarness h = new([]);
        await using ConfiguredAsyncDisposable scope = h.ConfigureAwait(true);
        TaskCompletionSource<MemberSearchSnapshot> directory = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = h.Socket.Members.DirectoryPageAsync().Returns(directory.Task);
        _ = h.Socket.Messages.SyncRoomAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new SyncRoomOutcome(OpStatus.Ok, false, [Snapshot(1, s_lan)]));

        ChatMessageItem opened = Assert.Single(await h.Session.LoadMessagesAsync(s_room).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true));
        Assert.StartsWith(Placeholder, opened.SenderName, StringComparison.Ordinal);

        Task named = NamesChanged(h.Session);
        directory.SetResult(NameDirectory.Page(Members()));
        await named.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        Assert.Equal("Lan", h.Session.WithMemberName(opened).SenderName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefusedOrFailedDirectory_IsNotAskedPerMessageOrLoad_ButAgainOnARoomListReload(bool throws)
    {
        SessionHarness h = new([]);
        await using ConfiguredAsyncDisposable scope = h.ConfigureAwait(true);
        _ = h.Socket.Members.DirectoryPageAsync()
            .Returns(_ => throws
                ? Task.FromException<MemberSearchSnapshot>(new InvalidOperationException("down"))
                : Task.FromResult(NameDirectory.Page(OpStatus.Forbidden, [])));
        ChatMessageSnapshot sent = Snapshot(1, s_lan);
        _ = h.Socket.Messages.SyncRoomAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new SyncRoomOutcome(OpStatus.Ok, false, [sent]));
        _ = h.Socket.Messages.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default, default)
            .ReturnsForAnyArgs((OpStatus.Ok, (IReadOnlyList<ChatMessageSnapshot>)[sent]));

        // The search waits for the request, so the failure is known afterwards.
        _ = await h.Session.Search.SearchRoomMessagesAsync(s_room, "noi").ConfigureAwait(true);
        _ = await h.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        _ = await h.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        h.PushTimeline(Push(Snapshot(2, s_minh)));
        h.PushTimeline(Push(Snapshot(3, s_stranger)));
        _ = await h.Session.Search.SearchRoomMessagesAsync(s_room, "noi").ConfigureAwait(true);
        _ = await h.Socket.Members.Received(1).DirectoryPageAsync().ConfigureAwait(true);

        Directory(h);
        Task named = NamesChanged(h.Session);
        _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
        await named.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        _ = await h.Socket.Members.Received(2).DirectoryPageAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task NamesArriving_KeepTheRowObjectsThatDidNotChange_AndDoNotScroll()
    {
        SessionHarness h = new([], store: await StoreWithRoomAsync().ConfigureAwait(true));
        TaskCompletionSource<MemberSearchSnapshot> directory = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = h.Socket.Members.DirectoryPageAsync().Returns(directory.Task);
        QueuedUIDispatcher ui = new();
        WorkspaceViewModel vm = ViewModel(h.Session, ui, []);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await vm.InitializeAsync().ConfigureAwait(true);
        h.PushTimeline(Push(Snapshot(1, SessionHarness.Me)));
        h.PushTimeline(Push(Snapshot(2, s_lan)));
        h.PushTimeline(Push(Snapshot(3, SessionHarness.Me)));
        ui.RunAll();
        TimelineEntryViewModel[] before = [.. vm.MessageTimeline.TimelineEntries];
        int scrolls = 0;
        vm.MessageTimeline.ScrollToBottomRequested += () => scrolls++;
        vm.MessageTimeline.ScrollToEntryRequested += _ => scrolls++;

        Task named = NamesChanged(h.Session);
        directory.SetResult(NameDirectory.Page(Members()));
        await named.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        ui.RunAll();

        TimelineEntryViewModel[] after = [.. vm.MessageTimeline.TimelineEntries];
        Assert.Equal(before.Length, after.Length);
        MessageEntryViewModel renamed = after.OfType<MessageEntryViewModel>().Single(r => r.SenderName == "Lan");
        for (int i = 0; i < after.Length; i++)
        {
            if (!ReferenceEquals(after[i], renamed))
            {
                Assert.Same(before[i], after[i]);
            }
        }

        Assert.Equal(0, scrolls);
    }

    [Fact]
    public async Task StoredPreview_IsNamedFromItsSenderId_WhenTheNameIsLearnt_AlsoWithoutLoadedMessages()
    {
        LocalWorkspaceStore store = await StoreWithRoomAsync().ConfigureAwait(true);
        await store.UpsertRoomAsync(Previewing(s_minh)).ConfigureAwait(true);
        SessionHarness h = new([], store: store);
        TaskCompletionSource<MemberSearchSnapshot> directory = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = h.Socket.Members.DirectoryPageAsync().Returns(directory.Task);
        QueuedUIDispatcher ui = new();
        WorkspaceViewModel vm = ViewModel(h.Session, ui, []);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await vm.InitializeAsync().ConfigureAwait(true);

        Task named = NamesChanged(h.Session);
        directory.SetResult(NameDirectory.Page(Members()));
        await named.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        ui.RunAll();

        Assert.Equal("Minh: ", vm.ConversationList.Conversations.Single(c => c.RoomId == s_room).PreviewPrefix);
        Assert.Equal(Placeholder + ": ", Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).LastMessageSenderPrefix);
    }

    [Fact]
    public async Task WithdrawnOrErasedPreview_GetsNoNameBack()
    {
        SessionHarness h = new([]);
        await using ConfiguredAsyncDisposable scope = h.ConfigureAwait(true);
        Directory(h);
        _ = await h.Session.MemberDirectory.SearchOrganizationMembersAsync(string.Empty).ConfigureAwait(true);
        ConversationRoomItem withdrawn = Previewing(s_lan) with { LastMessageSenderId = Guid.Empty, LastMessageSenderPrefix = string.Empty, LastMessagePreview = string.Empty };
        string erased = new LocalizationService().Get("ErasedMemberName") + ": ";

        Assert.Same(withdrawn, h.Session.WithMemberName(withdrawn));
        Assert.Equal("Lan: ", h.Session.WithMemberName(Previewing(s_lan)).LastMessageSenderPrefix);
        Assert.Equal(erased, h.Session.WithMemberName(Previewing(s_lan) with { IsLastMessageSenderErased = true }).LastMessageSenderPrefix);

        // A row stored before the erasure has no flag: the directory keeps the fact.
        Assert.Equal(erased, h.Session.WithMemberName(Previewing(s_lan)).LastMessageSenderPrefix);
    }

    [Theory]
    [InlineData(false, "Lan: ")]
    [InlineData(true, "Minh: ")]
    public async Task NameLearntWhileTheRoomListLoads_AndTheLoadedPreview_BothSurvive(bool newerMessage, string expected)
    {
        LocalWorkspaceStore store = await StoreWithRoomAsync().ConfigureAwait(true);
        await store.UpsertRoomAsync(Previewing(s_lan)).ConfigureAwait(true);
        SessionHarness h = new([], store: store);
        Directory(h);
        TaskCompletionSource<SyncRoomsOutcome> list = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = h.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(call =>
        {
            _ = asked.TrySetResult();
            return list.Task;
        });
        QueuedUIDispatcher ui = new();
        WorkspaceViewModel vm = ViewModel(h.Session, ui, []);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Task named = NamesChanged(h.Session);
        Task started = vm.InitializeAsync();
        await named.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        // The name reaches the view model while the load waits for the list, not while it is still at work.
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        ui.RunAll();

        long seq = newerMessage ? 2 : 1;
        list.SetResult(new SyncRoomsOutcome(
            OpStatus.Ok,
            [
                new ChatRoomSummarySnapshot(s_room, RoomKind.PrivateChannel, "phong", string.Empty, Guid.Empty, seq, 2, RoomMemberRole.Member, seq, 0, 0, 0)
                {
                    LastMessageSeq = seq,
                    LastMessageSenderId = newerMessage ? s_minh : s_lan,
                    LastMessagePreview = "noi dung",
                },
            ]));
        await started.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        ui.RunAll();

        Assert.Equal(expected, vm.ConversationList.Conversations.Single(c => c.RoomId == s_room).PreviewPrefix);
    }

    private static ConversationRoomItem Previewing(Guid sender)
        => new()
        {
            RoomId = s_room,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PrivateChannel,
            Title = "phong",
            LastActivityAtUtc = DateTimeOffset.UnixEpoch,
            LastSeq = 1,
            LastMessageSeq = 1,
            LastMessageSenderId = sender,
            LastMessageSenderPrefix = Placeholder + ": ",
            LastMessagePreview = "noi dung",
        };

    [Fact]
    public async Task ErasedSender_ShowsTheErasedLabel_AndTheRememberedNameIsDropped()
    {
        LoggedWorkspaceStore store = new() { OutlivesSessions = true };
        await store.SaveMemberNamesAsync([new MemberNameEntry(s_lan, "Lan", false)]).ConfigureAwait(true);
        await store.UpsertMessagesAsync(s_room, [new StoredMessage(Stored(1, s_lan), 1)]).ConfigureAwait(true);
        SessionHarness h = new([], store: store);
        List<ChatMessageItem> received = [];
        h.Session.MessageReceived += received.Add;
        ChatMessageItem earlier = Assert.Single(await h.Session.LoadCachedMessagesAsync(s_room).ConfigureAwait(true));
        Assert.Equal("Lan", earlier.SenderName);

        h.PushTimeline(Push(Snapshot(2, s_lan) with { SenderErased = true }));

        string erased = new LocalizationService().Get("ErasedMemberName");
        Assert.Equal(erased, Assert.Single(received).SenderName);
        Assert.Equal(erased, h.Session.WithMemberName(earlier).SenderName);
        await h.DisposeAsync().ConfigureAwait(true);
        Assert.Equal([new MemberNameEntry(s_lan, string.Empty, true)], await store.LoadMemberNamesAsync().ConfigureAwait(true));
    }

    private static Task<T> Signal<T>(TaskCompletionSource requested, Task<T> answer)
    {
        _ = requested.TrySetResult();
        return answer;
    }

    private static void Directory(SessionHarness h)
    {
        _ = h.Socket.Members.SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new MemberSearchSnapshot(OpStatus.Ok, Members().Item2, false, string.Empty, Guid.Empty));
    }

    private static (OpStatus, IReadOnlyList<OrganizationMemberSnapshot>) Members()
        => (OpStatus.Ok,
        [
            new OrganizationMemberSnapshot(s_lan, "Lan", "lan@example.test"),
            new OrganizationMemberSnapshot(s_minh, "Minh", "minh@example.test"),
        ]);

    private static Task NamesChanged(IMemberNameWorkspaceSession session)
    {
        TaskCompletionSource raised = new(TaskCreationOptions.RunContinuationsAsynchronously);
        session.MemberNamesChanged += () => _ = raised.TrySetResult();
        return raised.Task;
    }

    private static WorkspaceViewModel ViewModel(IWorkspaceSession session, QueuedUIDispatcher ui, List<string> notified)
        => new(
            session,
            ui,
            new LocalizationService(),
            new FakeFilePickerService(),
            onIncomingNotificationCandidate: message => notified.Add(message.SenderName));

    private static async Task<LocalWorkspaceStore> StoreWithRoomAsync()
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        await store.UpsertRoomAsync(new ConversationRoomItem
        {
            RoomId = s_room,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PrivateChannel,
            Title = "phong",
            LastActivityAtUtc = DateTimeOffset.UnixEpoch,
        }).ConfigureAwait(false);
        return store;
    }

    private static ConversationMemberItem Member(Guid id, string name)
        => new() { MemberId = id, DisplayName = name };

    private static ChatMessageItem Stored(long seq, Guid sender)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = s_room,
            RoomSeq = seq,
            SenderId = sender,
            SenderName = Placeholder,
            Body = "noi dung",
            CreatedAtUtc = DateTimeOffset.UnixEpoch,
        };

    private static ChatMessageSnapshot Snapshot(long seq, Guid sender)
        => new(Guid.CreateVersion7(), s_room, seq, seq, sender, Guid.Empty, MessageKind.User, Guid.Empty, "noi dung", [], false, seq, 0, false);

    private static ChatTimelinePush Push(ChatMessageSnapshot message) => new(message);
}
