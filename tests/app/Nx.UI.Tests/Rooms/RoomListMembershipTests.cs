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
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>The room list of the view models follows the pushed joins, removals and changes.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomListMembershipTests
{
    private static readonly Guid s_first = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_second = Guid.Parse("01930000-0000-7000-8000-00000000d002");
    private static readonly Guid s_joined = Guid.Parse("01930000-0000-7000-8000-00000000d003");
    private static readonly DateTimeOffset s_now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    private readonly IWorkspaceSession _session = CreateSession();
    private readonly FakeTimeProvider _time = new(s_now);

    [Fact]
    public async Task AJoinedRoom_AppearsAtTheTopWithItsUnreadCount()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.Sync(First(), Second(), Room(s_joined, "nhóm mới", s_now) with { UnreadCount = 3 });

            Assert.Equal([s_joined, s_first, s_second], vm.ConversationList.Conversations.Select(c => c.RoomId));
            Assert.Equal(3, vm.ConversationList.Conversations[0].UnreadCount);
            Assert.Equal(s_first, vm.Room.ActiveRoomId);
        }
    }

    [Fact]
    public async Task ARenamedOpenRoom_ShowsTheNewNameInTheListAndTheHeader_WithoutReloading()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            object untouched = vm.ConversationList.Conversations[1];
            this._session.ClearReceivedCalls();

            this.Sync(First() with { Title = "tên mới", Topic = "chủ đề mới", DisappearingSeconds = 60 }, Second());

            Assert.Equal("tên mới", vm.ConversationList.Conversations[0].Title);
            Assert.Equal("tên mới", vm.Room.ActiveRoomTitle);
            Assert.Equal(60, vm.Room.RoomActions.DisappearingSeconds);
            Assert.Same(untouched, vm.ConversationList.Conversations[1]);
            _ = await this._session.DidNotReceive().LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await this._session.DidNotReceive().LoadRoomsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TheOpenRoomRemoved_ClosesWithItsDraftAndFiles_AndOpensNoOtherRoom()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageComposer.ComposerText = "bản nháp";
            Attach(vm);
            _ = Assert.Single(vm.MessageComposer.Attachments.PendingAttachments);
            this._session.ClearReceivedCalls();

            this.Remove(s_first);

            Assert.Equal([s_second], vm.ConversationList.Conversations.Select(c => c.RoomId));
            AssertClosed(vm);
            Assert.Empty(vm.MessageComposer.Attachments.PendingAttachments);
            await this._session.Received().SaveDraftAsync(s_first, null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            await this.AssertNothingOpenedAsync().ConfigureAwait(true);
            Assert.True(vm.RemovedRoomNotice.IsVisible);
            this._time.Advance(TimeSpan.FromSeconds(5));
            Assert.False(vm.RemovedRoomNotice.IsVisible);

            // Added again later: nothing of the earlier membership comes back.
            this.Sync(First(), Second());
            await vm.SelectRoomAsync(s_first).ConfigureAwait(true);
            Assert.Equal(string.Empty, vm.MessageComposer.ComposerText);
            Assert.Empty(vm.MessageComposer.Attachments.PendingAttachments);
        }
    }

    [Fact]
    public async Task Dispose_StopsTheTimerOfTheRemovedRoomNotice()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        this.Remove(s_first);
        await vm.DisposeAsync().ConfigureAwait(true);

        this._time.Advance(TimeSpan.FromSeconds(5));

        Assert.True(vm.RemovedRoomNotice.IsVisible);
    }

    [Fact]
    public async Task TheActiveRoomRemovedWhileOnTheCompactList_OpensAndMarksNothing()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.SetCompactLayout(true);
            vm.BackToConversationListCommand.Execute(null);
            this._session.ClearReceivedCalls();

            this.Remove(s_first);

            AssertClosed(vm);
            Assert.Equal(3, Assert.Single(vm.ConversationList.Conversations).UnreadCount);
            await this.AssertNothingOpenedAsync().ConfigureAwait(true);
            Assert.False(vm.RemovedRoomNotice.IsVisible);
        }
    }

    [Fact]
    public async Task TheActiveRoomRemovedWithTheOmnichannelListOpen_OpensNoCustomerConversation()
    {
        ConversationRoomItem customer = Room(s_joined, "khách", s_now) with { Section = WorkspaceSection.Omnichannel, UnreadCount = 2 };
        _ = this._session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([First(), Second(), customer]));
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.SetCompactLayout(true);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            this._session.ClearReceivedCalls();

            this.Remove(s_first);

            AssertClosed(vm);
            await this.AssertNothingOpenedAsync().ConfigureAwait(true);
            Assert.False(vm.RemovedRoomNotice.IsVisible);
        }
    }

    [Fact]
    public async Task ARoomAReloadAlreadyDropped_IsStillClosedByThePush()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            _ = this._session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([Second()]));
            this._session.ContactsChanged += Raise.Event<Action>();
            this._session.ClearReceivedCalls();

            this.Remove(s_first);

            AssertClosed(vm);
            await this.AssertNothingOpenedAsync().ConfigureAwait(true);
            Assert.True(vm.RemovedRoomNotice.IsVisible);
        }
    }

    [Fact]
    public async Task LeavingTheOnlyRoom_LeavesNothingOfItOnScreen()
    {
        _ = this._session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([First()]));
        _ = this._session.LeaveRoomAsync(s_first, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.SetCompactLayout(true);
            await vm.SelectRoomAsync(s_first).ConfigureAwait(true);

            await vm.Room.RoomActions.LeaveCommand.ThenConfirmAsync(vm.Room.RoomActions.Confirmation).ConfigureAwait(true);

            AssertClosed(vm);
            Assert.False(vm.Navigation.IsMobileDetailsOpen);
        }
    }

    [Fact]
    public async Task ALeaveOfThisDeviceWhosePushComesFirst_StillOpensTheNextRoomWithoutANotice()
    {
        _ = this._session.LeaveRoomAsync(s_first, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            this._session.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_first, true);
            return Task.FromResult(OpStatus.Ok);
        });
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.Room.RoomActions.LeaveCommand.ThenConfirmAsync(vm.Room.RoomActions.Confirmation).ConfigureAwait(true);

            Assert.Equal(s_second, vm.Room.ActiveRoomId);
            Assert.True(vm.Navigation.IsDetailsPaneOpen);
            Assert.False(vm.RemovedRoomNotice.IsVisible);
        }
    }

    [Fact]
    public async Task APushedStrangerConversation_KeepsItsMarkThroughAnOlderReload()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> reply = new();
            _ = this._session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(reply.Task);
            // The contacts reload that would mark it again stays pending.
            _ = this._session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(new TaskCompletionSource<ContactsSnapshot>().Task);
            this._session.ContactsChanged += Raise.Event<Action>();

            this.Sync(First(), Second(), Room(s_joined, "người lạ", s_now) with { Kind = ConversationKind.Direct, PeerMemberId = Guid.CreateVersion7() });
            reply.SetResult([First(), Second()]);
            this.Remove(s_second);

            Assert.True(vm.ConversationList.HasStrangerConversations);
        }
    }

    [Fact]
    public async Task ABackgroundRoomRemoved_LeavesTheOpenRoomAndItsDraftAlone()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageComposer.ComposerText = "đang gõ";

            this.Remove(s_second);

            Assert.Equal([s_first], vm.ConversationList.Conversations.Select(c => c.RoomId));
            Assert.Equal(s_first, vm.Room.ActiveRoomId);
            Assert.Equal("đang gõ", vm.MessageComposer.ComposerText);
            Assert.False(vm.RemovedRoomNotice.IsVisible);
        }
    }

    [Fact]
    public async Task APushDuringAReload_WinsOverTheOlderReply()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> reply = new();
            _ = this._session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(reply.Task);
            this._session.ContactsChanged += Raise.Event<Action>();

            this.Remove(s_second);
            this.Sync(First(), Room(s_joined, "nhóm mới", s_now));
            reply.SetResult([First(), Second()]);

            Assert.Equal([s_joined, s_first], vm.ConversationList.Conversations.Select(c => c.RoomId));
        }
    }

    [Fact]
    public async Task AfterDispose_NothingIsApplied()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await vm.DisposeAsync().ConfigureAwait(true);

        this.Sync(First(), Second(), Room(s_joined, "nhóm mới", s_now));
        this.Remove(s_first);

        Assert.Equal([s_first, s_second], vm.ConversationList.Conversations.Select(c => c.RoomId));
    }

    private static void AssertClosed(WorkspaceViewModel vm)
    {
        Assert.Equal(Guid.Empty, vm.Room.ActiveRoomId);
        Assert.Equal(string.Empty, vm.Room.ActiveRoomTitle);
        Assert.Equal(string.Empty, vm.MessageComposer.ComposerText);
        Assert.False(vm.MessageComposer.IsComposerVisible);
        Assert.Empty(vm.MessageTimeline.TimelineEntries);
        Assert.False(vm.Navigation.IsMobileConversationOpen);
        Assert.False(vm.Navigation.IsDetailsPaneOpen);
        Assert.Null(vm.ConversationList.SelectedConversation);
    }

    private async Task AssertNothingOpenedAsync()
    {
        _ = await this._session.DidNotReceive().LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this._session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private static void Attach(WorkspaceViewModel vm)
        => Assert.True(vm.MessageComposer.Attachments.PrepareScreenshotAttachment()(
            new ChatAttachmentPreview { FileName = "plan.png", FileSizeLabel = "3 B", PreviewTitle = "plan.png", PreviewSummary = "plan.png" },
            new PickedMediaFile { FileName = "plan.png", ContentType = "image/png", Data = [1, 2, 3] }));

    private void Sync(params ConversationRoomItem[] rooms)
        => this._session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(new List<ConversationRoomItem>(rooms));

    private void Remove(Guid roomId)
        => this._session.RoomRemoved += Raise.Event<Action<Guid, bool>>(roomId, false);

    private async Task<WorkspaceViewModel> StartAsync()
    {
        WorkspaceViewModel vm = new(this._session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), this._time);
        await vm.InitializeAsync().ConfigureAwait(true);
        Assert.Equal(s_first, vm.Room.ActiveRoomId);
        return vm;
    }

    private static ConversationRoomItem First() => Room(s_first, "kênh một", s_now.AddMinutes(-1));

    private static ConversationRoomItem Second() => Room(s_second, "kênh hai", s_now.AddMinutes(-2)) with { UnreadCount = 3 };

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

    private static IWorkspaceSession CreateSession()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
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
        IReadOnlyList<ConversationRoomItem> rooms = [First(), Second()];
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadDraftsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _ = session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new LoadQuickRepliesResult(OpStatus.Ok, [])));
        _ = session.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadOmnichannelLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        return session;
    }
}
