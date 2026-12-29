// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Workspace;

/// <summary>Loading the data again refreshes what is on screen and chooses nothing for the member.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class WorkspaceReloadTests
{
    private static readonly Guid s_first = Guid.Parse("01930000-0000-7000-8000-00000000e001");
    private static readonly Guid s_second = Guid.Parse("01930000-0000-7000-8000-00000000e002");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000e003");
    private static readonly DateTimeOffset s_now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(s_now);
    private readonly Dictionary<Guid, List<ChatMessageItem>> _messages = new()
    {
        [s_first] = [Message(s_first, 1), Message(s_first, 2)],
        [s_second] = [Message(s_second, 1)],
    };

    private List<ConversationRoomItem> _rooms = [First(), Second()];
    private readonly IWorkspaceSession _session;

    public WorkspaceReloadTests() => _session = this.CreateSession();

    [Fact]
    public async Task AFilteredList_TheOpenRoomIsRefreshed_AndNoOtherIsOpened()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.ConversationList.SearchQuery = "hai";
            Assert.Equal([s_second], vm.ConversationList.Conversations.Select(c => c.RoomId));
            _session.ClearReceivedCalls();

            this.Reconnect();

            Assert.Equal(s_first, vm.Room.ActiveRoomId);
            _ = await _session.Received(1).LoadMessagesAsync(s_first, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await _session.DidNotReceive().LoadMessagesAsync(s_second, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await _session.DidNotReceive().MarkReadAsync(s_second, Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task NoOpenRoom_AReconnectOpensNone()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            _rooms = [Second()];
            _session.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_first, false);
            _session.ClearReceivedCalls();

            this.Reconnect();

            Assert.Equal(Guid.Empty, vm.Room.ActiveRoomId);
            await this.AssertNothingOpenedOrReadAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task APhoneOnTheList_StaysThere_AndReadsOnlyWhenTheRoomIsShownAgain()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.SetCompactLayout(true);
            vm.BackToConversationListCommand.Execute(null);
            _session.ClearReceivedCalls();
            this.ArriveWhileOffline(3, 4);

            this.Reconnect();

            Assert.False(vm.Navigation.IsMobileConversationOpen);
            _ = await _session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

            vm.ConversationList.SelectedConversation = vm.ConversationList.Conversations.Single(c => c.RoomId == s_first);

            Assert.True(vm.Navigation.IsMobileConversationOpen);
            _ = await _session.Received(1).MarkReadAsync(s_first, 4, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task APhoneOnTheList_APushToTheRoomLeftBehindStaysUnread()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.SetCompactLayout(true);
            vm.BackToConversationListCommand.Execute(null);

            _session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(Message(s_first, 3));

            Assert.Equal(1, vm.ConversationList.Conversations.Single(c => c.RoomId == s_first).UnreadCount);
        }
    }

    [Fact]
    public async Task MissedMessages_BroughtByAReconnectWhileNotInFront_AreReadWhenTheAppComesBack()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.Navigation.IsInView = false;
            _session.ClearReceivedCalls();
            this.ArriveWhileOffline(3, 4);

            this.Reconnect();

            Assert.Equal([1L, 2L, 3L, 4L], ShownSeqs(vm));
            Assert.Equal(2, vm.ConversationList.Conversations.Single(c => c.RoomId == s_first).UnreadCount);
            _ = await _session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

            vm.Navigation.IsInView = true;

            _ = await _session.Received(1).MarkReadAsync(s_first, 4, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task APhoneComingBack_ReadsOnTheConversation_ButNotOnTheList(bool onList, int marks)
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.SetCompactLayout(true);
            vm.ConversationList.SelectedConversation = vm.ConversationList.Conversations.Single(c => c.RoomId == s_first);
            Assert.True(vm.Navigation.IsMobileConversationOpen);
            if (onList)
            {
                vm.BackToConversationListCommand.Execute(null);
            }

            vm.Navigation.IsInView = false;
            _session.ClearReceivedCalls();
            _session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(Message(s_first, 3));

            vm.Navigation.IsInView = true;

            _ = await _session.Received(marks).MarkReadAsync(s_first, 3, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task APhoneOnTheDetails_ReadsWhenTheyAreClosed()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.SetCompactLayout(true);
            vm.ToggleDetailsPaneCommand.Execute(null);
            _session.ClearReceivedCalls();
            this.ArriveWhileOffline(3);

            this.Reconnect();

            Assert.True(vm.Navigation.IsMobileDetailsOpen);
            _ = await _session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

            vm.ToggleDetailsPaneCommand.Execute(null);

            _ = await _session.Received(1).MarkReadAsync(s_first, 3, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ARoomOnScreenAtItsEnd_IsReadAfterAReconnect()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            int scrolls = 0;
            vm.MessageTimeline.ScrollToBottomRequested += () => scrolls++;
            this.ArriveWhileOffline(3);

            this.Reconnect();

            Assert.Equal(1, scrolls);
            _ = await _session.Received(1).MarkReadAsync(s_first, 3, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AReaderScrolledUp_StaysThere_WithDrawerComposerAndOlderRows()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageTimeline.UpdateScrollAtBottom(false);
            vm.MessageComposer.ComposerText = "đang gõ";
            vm.Room.DetailsDrawer.SubPane = DetailsSubPane.Members;
            int scrolls = 0;
            vm.MessageTimeline.ScrollToBottomRequested += () => scrolls++;
            _session.ClearReceivedCalls();
            this.ArriveWhileOffline(3, 4);
            // The newest page no longer holds the oldest row the reader has.
            _messages[s_first].RemoveAt(0);

            this.Reconnect();

            Assert.Equal(0, scrolls);
            Assert.False(vm.MessageTimeline.IsAtBottom);
            Assert.Equal(2, vm.MessageTimeline.FloatingNewMessageCount);
            Assert.Equal([1L, 2L, 3L, 4L], ShownSeqs(vm));
            Assert.Equal("đang gõ", vm.MessageComposer.ComposerText);
            Assert.Equal(DetailsSubPane.Members, vm.Room.DetailsDrawer.SubPane);
            Assert.True(vm.Navigation.IsDetailsPaneOpen);
            _ = await _session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(WorkspaceSection.InternalChat)]
    [InlineData(WorkspaceSection.Omnichannel)]
    public async Task AnOpenRoomGoneAfterAReload_IsClosedWithItsNotice_AndKeepsItsDraft(WorkspaceSection section)
    {
        _rooms = [First() with { Section = section }, Second()];
        WorkspaceViewModel vm = this.Create();
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SwitchSectionCommand.ExecuteAsync(section).ConfigureAwait(true);
            await vm.SelectRoomAsync(s_first).ConfigureAwait(true);
            vm.MessageComposer.ComposerText = "bản nháp";
            _session.ClearReceivedCalls();
            _rooms = [Second()];

            this.Reconnect();

            Assert.Equal(Guid.Empty, vm.Room.ActiveRoomId);
            Assert.Equal(string.Empty, vm.MessageComposer.ComposerText);
            Assert.Empty(vm.MessageTimeline.TimelineEntries);
            Assert.True(vm.RemovedRoomNotice.IsVisible);
            await this.AssertNothingOpenedOrReadAsync().ConfigureAwait(true);
            await _session.DidNotReceive().SaveDraftAsync(s_first, null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AnOverseenRoom_StaysOpenAlthoughTheOwnListNeverHoldsIt()
    {
        _rooms = [First() with { IsOverseeReadOnly = true }, Second()];
        WorkspaceViewModel vm = this.Create();
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);

            // An overseen room stands after the member's own, so it is not the one opened at the start.
            await vm.SelectRoomAsync(s_first).ConfigureAwait(true);
            _rooms = [Second()];

            _session.ContactsChanged += Raise.Event<Action>();
            this.Reconnect();

            Assert.Equal(s_first, vm.Room.ActiveRoomId);
            Assert.False(vm.RemovedRoomNotice.IsVisible);
        }
    }

    [Fact]
    public async Task ScrollingToTheEndByHand_MarksTheRoomOnce()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageTimeline.UpdateScrollAtBottom(false);
            this.ArriveWhileOffline(3);
            this.Reconnect();
            _session.ClearReceivedCalls();

            vm.MessageTimeline.UpdateScrollAtBottom(true);
            vm.MessageTimeline.UpdateScrollAtBottom(true);

            _ = await _session.Received(1).MarkReadAsync(s_first, 3, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(0, vm.ConversationList.Conversations.Single(c => c.RoomId == s_first).UnreadCount);
        }
    }

    [Fact]
    public async Task APhoneShowingTheOpenRoomWithoutSelectingItAgain_MarksIt()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.SetCompactLayout(true);
            vm.BackToConversationListCommand.Execute(null);
            _session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(Message(s_first, 3));
            _session.ClearReceivedCalls();

            // What a hit of the message search in the open room does.
            vm.Navigation.IsMobileConversationOpen = true;

            _ = await _session.Received(1).MarkReadAsync(s_first, 3, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ARoomOpenedWhileAReloadRuns_IsNotDroppedByTheOlderList()
    {
        Guid direct = Guid.Parse("01930000-0000-7000-8000-00000000e004");
        _ = _session.OpenDirectConversationAsync(s_peer, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ConversationRoomItem?>(Room(direct, "riêng", s_now) with { Kind = ConversationKind.Direct, PeerMemberId = s_peer }));
        _messages[direct] = [];
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> reply = new();
            _ = _session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(reply.Task);
            this.Reconnect();

            await vm.OpenDirectConversationWithMemberAsync(s_peer).ConfigureAwait(true);
            reply.SetResult([First(), Second()]);

            Assert.Equal(direct, vm.Room.ActiveRoomId);
            Assert.False(vm.RemovedRoomNotice.IsVisible);
            Assert.Contains(vm.ConversationList.Conversations, c => c.RoomId == direct);
        }
    }

    [Fact]
    public async Task AConversationTheServerSaysIsGone_IsClosedWithItsNotice()
    {
        _rooms = [First() with { Section = WorkspaceSection.Omnichannel }, Second()];
        WorkspaceViewModel vm = this.Create();
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            Assert.Equal(s_first, vm.Room.ActiveRoomId);

            _session.OmnichannelConversationGone += Raise.Event<Action<Guid>>(s_first);

            Assert.Equal(Guid.Empty, vm.Room.ActiveRoomId);
            Assert.Empty(vm.ConversationList.Conversations);
            Assert.True(vm.RemovedRoomNotice.IsVisible);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailedMessageLoad_RemovesNoRowAndMarksNothing(bool atBottom)
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageTimeline.UpdateScrollAtBottom(atBottom);
            _session.ClearReceivedCalls();
            this.ArriveWhileOffline(3);
            _messages[s_first] = [];
            _ = _session.LastMessageLoadFailed(s_first).Returns(true);

            this.Reconnect();

            Assert.Equal([1L, 2L], ShownSeqs(vm));
            _ = await _session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFirstLoadOnAPhone_ShowsTheListAndOpensNothing(bool fromCache)
    {
        if (fromCache)
        {
            _ = _session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([First(), Second()]));
        }

        WorkspaceViewModel vm = this.Create();
        await using (vm.ConfigureAwait(true))
        {
            vm.SetCompactLayout(true);

            await vm.InitializeAsync().ConfigureAwait(true);

            Assert.Equal(2, vm.ConversationList.Conversations.Count);
            Assert.Equal(Guid.Empty, vm.Room.ActiveRoomId);
            Assert.False(vm.Navigation.IsMobileConversationOpen);
            await this.AssertNothingOpenedOrReadAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ACatchUpOfTheOpenConversation_ShowsAtOnceWithoutMovingTheReader()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageTimeline.UpdateScrollAtBottom(false);
            int scrolls = 0;
            vm.MessageTimeline.ScrollToBottomRequested += () => scrolls++;
            _session.ClearReceivedCalls();
            this.Cache(s_first, Message(s_first, 1) with { IsRecalled = true, Body = string.Empty, ModSeq = 9 }, Message(s_first, 2));

            _session.OmnichannelMessagesCaughtUp += Raise.Event<Action<Guid>>(s_first);

            Assert.True(Rows(vm)[0].IsRecalled);
            Assert.Equal(0, scrolls);
            _ = await _session.DidNotReceive().LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ACatchUpOfAnotherLoadedConversation_ShowsWhenItIsOpened()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.SelectRoomAsync(s_second).ConfigureAwait(true);
            await vm.SelectRoomAsync(s_first).ConfigureAwait(true);
            _messages[s_second] = [Message(s_second, 1) with { IsRecalled = true, Body = string.Empty, ModSeq = 9 }];

            _session.OmnichannelMessagesCaughtUp += Raise.Event<Action<Guid>>(s_second);
            Assert.Equal(s_first, vm.Room.ActiveRoomId);
            await vm.SelectRoomAsync(s_second).ConfigureAwait(true);

            Assert.True(Assert.Single(Rows(vm)).IsRecalled);
        }
    }

    private static List<MessageEntryViewModel> Rows(WorkspaceViewModel vm)
        => [.. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];

    private static IEnumerable<long> ShownSeqs(WorkspaceViewModel vm)
        => Rows(vm).Select(r => (long)BitConverter.ToInt32(r.MessageId.ToByteArray()));

    private async Task AssertNothingOpenedOrReadAsync()
    {
        _ = await _session.DidNotReceive().LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private void ArriveWhileOffline(params long[] seqs)
    {
        foreach (long seq in seqs)
        {
            _messages[s_first].Add(Message(s_first, seq));
        }

        _rooms = [First() with { LastSeq = seqs[^1], UnreadCount = seqs.Length }, Second()];
    }

    private void Cache(Guid roomId, params ChatMessageItem[] messages)
        => _ = _session.LoadCachedMessagesAsync(roomId, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>(messages));

    private void Reconnect()
        => ((ISessionConnectionWorkspaceSession)_session).ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);

    private WorkspaceViewModel Create()
        => new(_session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), _time);

    private async Task<WorkspaceViewModel> StartAsync()
    {
        WorkspaceViewModel vm = this.Create();
        await vm.InitializeAsync().ConfigureAwait(true);
        Assert.Equal(s_first, vm.Room.ActiveRoomId);
        return vm;
    }

    private static ConversationRoomItem First() => Room(s_first, "kênh một", s_now.AddMinutes(-1)) with { LastSeq = 2 };

    private static ConversationRoomItem Second() => Room(s_second, "kênh hai", s_now.AddMinutes(-2));

    private static ConversationRoomItem Room(Guid id, string title, DateTimeOffset activity)
        => new()
        {
            RoomId = id,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = title,
            LastSeq = 1,
            LastActivityAtUtc = activity,
        };

    private static ChatMessageItem Message(Guid roomId, long seq)
        => new()
        {
            MessageId = new Guid((int)seq, 0, 0, roomId.ToByteArray()[8..]),
            RoomId = roomId,
            RoomSeq = seq,
            ModSeq = seq,
            SenderId = s_peer,
            SenderName = "Đồng nghiệp",
            Body = $"m{seq}",
            CreatedAtUtc = s_now.AddMinutes(-10 + seq),
        };

    private IWorkspaceSession CreateSession()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        _ = ((ISessionConnectionWorkspaceSession)session).ConnectionState.Returns(WorkspaceConnectionState.Connected);
        _ = session.Account.Returns(new ServerAccountDescriptor
        {
            ScopeKey = "0123456789abcdef",
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "Organization",
            MemberId = Guid.Parse("01930000-0000-7000-8000-000000000002"),
            DisplayName = "Tôi",
        });
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<IReadOnlyList<ConversationRoomItem>>(_rooms));
        _ = session.LoadDraftsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _ = session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<ChatMessageItem>>([.. _messages[call.Arg<Guid>()]]));
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new LoadQuickRepliesResult(OpStatus.Ok, [])));
        _ = session.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadOmnichannelLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        return session;
    }
}
