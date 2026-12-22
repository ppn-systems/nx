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
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Workspace;

/// <summary>Facade-level wiring of the composer-tool modals, the message-details modal and the details-drawer collaborators.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class WorkspaceDrawerAndToolsWiringTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    private static ConversationListItemViewModel[] Groups(WorkspaceViewModel vm)
        => [.. vm.ConversationList.Conversations.Where(static c => c.Kind != ConversationKind.Direct)];

    private static IWorkspaceSession CreateBlockedSession(bool sendUnavailable)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Create(
            new HashSet<string> { "omnichannel.conversation.read", "omnichannel.conversation.handle", "omnichannel.note.write" }));
        ConversationRoomItem room = new()
        {
            RoomId = ChannelVmFixture.Room,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
            Title = "Lan",
            ChannelContactId = ChannelVmFixture.Contact,
            ChannelAccountId = Guid.Parse("01930000-0000-7000-8000-00000000e601"),
            IsExternalSendUnavailable = sendUnavailable,
            LastSeq = 1,
            LastActivityAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero),
        };
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadChannelAccountNoticesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChannelAccountNoticeItem>>([]));
        _ = session.LoadRoomBoardItemsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<RoomBoardEntryItem>>([]));
        _ = session.UpsertRoomBoardItemAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<RoomBoardItemKind>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<DateTimeOffset?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, RoomBoardEntryItem?)>((
                OpStatus.Ok,
                new RoomBoardEntryItem { ItemId = Guid.NewGuid(), RoomId = ChannelVmFixture.Room, AuthorId = Guid.NewGuid(), AuthorName = "A", Title = "t" })));
        _ = session.SendMessageAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(new ChatMessageItem
            {
                MessageId = Guid.NewGuid(),
                RoomId = call.ArgAt<Guid>(0),
                RoomSeq = 2,
                SenderId = Guid.NewGuid(),
                SenderName = "Tôi",
                ClientMessageId = call.ArgAt<Guid>(1),
                Body = call.ArgAt<string>(2),
                IsMine = true,
                DeliveryState = MessageDeliveryState.Sent,
            }));
        return session;
    }

    private static async Task RunShowcaseAsync(Func<WorkspaceViewModel, ShowcaseWorkspaceSession, LocalizationService, Task> body)
    {
        FakeTimeProvider time = new(s_now);
        LocalizationService loc = new();
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), loc, new InMemoryFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await body(vm, session, loc).ConfigureAwait(true);
            }
        }
    }

    private static async Task CreateOwnedGroupAsync(WorkspaceViewModel vm)
    {
        await vm.CreateGroupModal.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
        vm.CreateGroupModal.Candidates[0].IsSelected = true;
        vm.CreateGroupModal.Name = "Nhóm kiểm thử";
        await vm.CreateGroupModal.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    [Fact]
    public async Task QuickBoardModal_Confirm_PostsTheSummaryThroughTheFacadeSendGuard()
    {
        IWorkspaceSession session = CreateBlockedSession(sendUnavailable: true);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.True(vm.MessageComposer.IsSendBlocked);
            vm.MessageComposer.QuickBoardModal.OpenNoteCommand.Execute(null);
            Assert.True(vm.MessageComposer.QuickBoardModal.IsOpen);
            vm.MessageComposer.QuickBoardModal.Title = "Nhắc";
            await vm.MessageComposer.QuickBoardModal.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.Received(1).UpsertRoomBoardItemAsync(
                Guid.Empty, ChannelVmFixture.Room, RoomBoardItemKind.Note, "Nhắc", string.Empty, null, true, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await session.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default, default!, default, default, default!, default, default!).ConfigureAwait(true);

            vm.MessageComposer.SetInternalNoteModeCommand.Execute(null);
            vm.MessageComposer.QuickBoardModal.OpenNoteCommand.Execute(null);
            vm.MessageComposer.QuickBoardModal.Title = "Ghi chú";
            await vm.MessageComposer.QuickBoardModal.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.Received(1).SendMessageAsync(
                ChannelVmFixture.Room, Arg.Any<Guid>(), "Ghi chú", Arg.Any<QuoteReplyPreview?>(), true, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SendContactModal_Pick_PostsTheCardThroughTheFacadeSendGuard()
    {
        Guid colleague = Guid.Parse("01930000-0000-7000-8000-00000000e701");
        IWorkspaceSession blocked = CreateBlockedSession(sendUnavailable: true);
        _ = blocked.LoadOrganizationDirectoryAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>(
            [new ConversationMemberItem { MemberId = colleague, DisplayName = "Tùng", RoleLabel = "Agent" }]));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(blocked, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.MessageComposer.SendContactModal.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(vm.MessageComposer.SendContactModal.IsOpen);
            await vm.MessageComposer.SendContactModal.Candidates[0].StartChatCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.False(vm.MessageComposer.SendContactModal.IsOpen);
            _ = await blocked.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default, default!, default, default, default!, default, default!).ConfigureAwait(true);
        }

        await RunShowcaseAsync(async (chat, _, loc) =>
        {
            await chat.MessageComposer.SendContactModal.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            DirectoryMemberItemViewModel candidate = chat.MessageComposer.SendContactModal.Candidates[0];
            int before = chat.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Count();

            await candidate.StartChatCommand.ExecuteAsync(null).ConfigureAwait(true);

            MessageEntryViewModel[] after = [.. chat.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
            Assert.Equal(before + 1, after.Length);
            Assert.StartsWith(loc.ContactCardPrefix + " " + candidate.DisplayName, after[^1].Model.Content.ShownBody, StringComparison.Ordinal);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task MessageDetails_TimelineEntryViewDetails_OpensTheModalForTheMessage()
    {
        await RunShowcaseAsync((vm, _, _) =>
        {
            MessageEntryViewModel? entry = vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().FirstOrDefault(static m => m.ViewDetailsCommand is not null);
            Assert.NotNull(entry);

            entry.ViewDetailsCommand!.Execute(null);

            Assert.True(vm.MessageTimeline.MessageDetails.IsOpen);
            Assert.Equal(entry.SenderName, vm.MessageTimeline.MessageDetails.SenderName);
            Assert.Equal(vm.Room.ActiveRoomTitle, vm.MessageTimeline.MessageDetails.RoomTitle);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task RoomDrawer_SelectRoom_LoadsActionsManagementMembersAndClearsInChatSearch()
    {
        await RunShowcaseAsync(async (vm, session, loc) =>
        {
            ConversationListItemViewModel[] groups = Groups(vm);
            Assert.True(groups.Length >= 2);
            await vm.SelectRoomAsync(groups[0].RoomId).ConfigureAwait(true);
            vm.MessageTimeline.InChatSearch.Query = "xin";
            await vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

            await vm.SelectRoomAsync(groups[1].RoomId).ConfigureAwait(true);

            ConversationRoomItem room = ((IActiveRoomContext)vm.Room).ActiveRoom!;
            IReadOnlyList<ConversationMemberItem> members = await session.LoadMembersAsync(room.RoomId).ConfigureAwait(true);
            Assert.Empty(vm.MessageTimeline.InChatSearch.Results);
            Assert.Equal(string.Empty, vm.MessageTimeline.InChatSearch.Query);
            Assert.Equal(room.IsPinned, vm.Room.RoomActions.IsPinned);
            Assert.Equal(room.IsHidden, vm.Room.RoomActions.IsHidden);
            Assert.Equal(room.DisappearingSeconds, vm.Room.RoomActions.DisappearingSeconds);
            Assert.Equal(room.IsMuted, vm.Room.IsActiveRoomMuted);
            Assert.Equal((room.MemberPermissions & RoomMemberPermissions.PinMessagesAndNotes) != 0, vm.Room.Management.AllowPinMessages);
            Assert.Equal(room.HighlightAdminMessages, vm.Room.Management.HighlightAdminMessages);
            Assert.Equal(room.AllowNewMemberHistory, vm.Room.Management.AllowNewMemberHistory);
            Assert.Equal(loc.FormatMemberCount(Math.Max(room.MemberCount, members.Count)), vm.Room.RoomMembers.CountText);
            Assert.Equal(members.Count, vm.Room.RoomMembers.Entries.Count);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task RoomDrawer_SyncWorkspace_ReloadsTheActiveRoomDetailsAndClearsInChatSearch()
    {
        await RunShowcaseAsync(async (vm, session, _) =>
        {
            ConversationListItemViewModel group = Groups(vm)[0];
            await vm.SelectRoomAsync(group.RoomId).ConfigureAwait(true);
            vm.MessageTimeline.InChatSearch.Query = "pending";
            vm.Room.RoomMembers.Entries.Clear();

            await vm.SyncWorkspaceAsync().ConfigureAwait(true);

            IReadOnlyList<ConversationMemberItem> members = await session.LoadMembersAsync(group.RoomId).ConfigureAwait(true);
            Assert.Equal(string.Empty, vm.MessageTimeline.InChatSearch.Query);
            Assert.Equal(members.Count, vm.Room.RoomMembers.Entries.Count);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task Management_Toggle_AppliesTheSavedRoomAndRebuildsTheTimeline()
    {
        await RunShowcaseAsync(async (vm, _, _) =>
        {
            await CreateOwnedGroupAsync(vm).ConfigureAwait(true);

            Assert.True(vm.Room.CanManageActiveRoom);
            bool next = !vm.Room.Management.HighlightAdminMessages;

            vm.Room.Management.HighlightAdminMessages = next;

            Assert.Equal(next, ((IActiveRoomContext)vm.Room).ActiveRoom!.HighlightAdminMessages);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task RoomActions_TogglePin_RefreshesTheConversationList()
    {
        await RunShowcaseAsync(async (vm, _, _) =>
        {
            ConversationListItemViewModel group = Groups(vm).First(static c => !c.IsPinned);
            await vm.SelectRoomAsync(group.RoomId).ConfigureAwait(true);

            await vm.Room.RoomActions.TogglePinCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(vm.Room.RoomActions.IsPinned);
            Assert.True(vm.ConversationList.Conversations.First(c => c.RoomId == group.RoomId).IsPinned);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task RoomActions_ClearHistory_EmptiesTheTimelineAndSharedMedia()
    {
        await RunShowcaseAsync(async (vm, _, _) =>
        {
            Assert.NotEmpty(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>());

            await vm.Room.RoomActions.ClearHistoryCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Empty(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>());
            Assert.False(vm.MessageTimeline.SharedMedia.HasPhotosVideos);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task RoomMembers_ShowSelfOnlineStatusChange_RebuildsTheEntries()
    {
        await RunShowcaseAsync((vm, _, _) =>
        {
            Guid me = vm.Account.MemberId;
            RoomMemberEntryViewModel self = vm.Room.RoomMembers.Entries.First(m => m.MemberId == me);
            Assert.True(self.IsOnline);

            vm.ApplyPreferences(new UserPreferences { ShowOnlineStatus = false });

            RoomMemberEntryViewModel rebuilt = vm.Room.RoomMembers.Entries.First(m => m.MemberId == me);
            Assert.NotSame(self, rebuilt);
            Assert.False(rebuilt.IsOnline);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task AddMembersModal_Confirm_RefreshesTheMemberEntriesAndCountThroughRoomMembers()
    {
        await RunShowcaseAsync(async (vm, _, loc) =>
        {
            await CreateOwnedGroupAsync(vm).ConfigureAwait(true);
            int before = vm.Room.RoomMembers.Entries.Count;

            await vm.Room.AddMembersModal.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            AddMemberCandidateViewModel candidate = vm.Room.AddMembersModal.Candidates.First(static c => c.CanSelect);
            candidate.IsSelected = true;
            await vm.Room.AddMembersModal.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(before + 1, vm.Room.RoomMembers.Entries.Count);
            Assert.Equal(loc.FormatMemberCount(vm.Room.RoomMembers.Entries.Count), vm.Room.RoomMembers.CountText);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task MuteAndEditProfileModals_ReadTheActiveRoomThroughTheContext()
    {
        await RunShowcaseAsync(async (vm, _, _) =>
        {
            ConversationListItemViewModel[] groups = Groups(vm);
            await vm.SelectRoomAsync(groups[0].RoomId).ConfigureAwait(true);
            await vm.SelectRoomAsync(groups[1].RoomId).ConfigureAwait(true);

            await vm.HeaderEditOrProfileCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(vm.Room.EditRoomProfileModal.IsOpen);
            Assert.Equal(groups[1].Title, vm.Room.EditRoomProfileModal.Name);

            vm.Room.EditRoomProfileModal.CloseCommand.Execute(null);
            await vm.Room.MuteModal.OpenOrUnmuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(vm.Room.MuteModal.IsOpen);
            await vm.Room.MuteModal.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(((IActiveRoomContext)vm.Room).ActiveRoom!.IsMuted);
            Assert.Equal(groups[1].RoomId, vm.Room.ActiveRoomId);
        }).ConfigureAwait(true);
    }
}
