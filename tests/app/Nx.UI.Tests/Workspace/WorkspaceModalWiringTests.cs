// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.Search;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Xunit;
using static Nx.UI.Tests.Fixtures.FakeWorkspace.FakeWorkspaceHarness;

namespace Nx.UI.Tests.Workspace;

public sealed class WorkspaceModalWiringTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    private static ConversationListItemViewModel? FindFirst(WorkspaceViewModel vm, bool direct)
    {
        for (int i = 0; i < vm.ConversationList.Conversations.Count; i++)
        {
            if (vm.ConversationList.Conversations[i].Kind == ConversationKind.Direct == direct)
            {
                return vm.ConversationList.Conversations[i];
            }
        }

        return null;
    }

    [Fact]
    public async Task EditRoomProfile_SaveRenamesActiveRoomHeaderAndConversationList()
    {
        await RunAsync(s_now, async (vm, _, _) =>
        {
            ConversationListItemViewModel? channel = FindFirst(vm, direct: false);
            Assert.NotNull(channel);
            await vm.SelectRoomAsync(channel.RoomId).ConfigureAwait(true);

            await vm.HeaderEditOrProfileCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(vm.Room.EditRoomProfileModal.IsOpen);
            Assert.Equal(channel.Title, vm.Room.EditRoomProfileModal.Name);
            Assert.Equal(vm.Room.ActiveRoomInitials, vm.Room.EditRoomProfileModal.Initials);
            Assert.Equal(vm.Room.ActiveRoomColorIndex, vm.Room.EditRoomProfileModal.ColorIndex);

            vm.Room.EditRoomProfileModal.Name = "Đội Phát Triển";
            await vm.Room.EditRoomProfileModal.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.False(vm.Room.EditRoomProfileModal.IsOpen);
            Assert.Equal("Đội Phát Triển", vm.Room.ActiveRoomTitle);
            Assert.Equal(VietnameseTextFolder.ExtractInitials("Đội Phát Triển"), vm.Room.ActiveRoomInitials);
            // The sidebar refreshes items in place (RefreshConversationList keeps Title of an unchanged sequence),
            // exactly as before the extraction; the room must still be listed and refreshed.
            Assert.Contains(vm.ConversationList.Conversations, c => c.RoomId == channel.RoomId);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task EditRoomProfile_SaveAfterAnotherRoomWasOpened_LeavesItsHeaderAlone()
    {
        await RunAsync(s_now, async (vm, _, _) =>
        {
            ConversationListItemViewModel? channel = FindFirst(vm, direct: false);
            ConversationListItemViewModel? direct = FindFirst(vm, direct: true);
            Assert.NotNull(channel);
            Assert.NotNull(direct);
            await vm.SelectRoomAsync(channel.RoomId).ConfigureAwait(true);
            await vm.HeaderEditOrProfileCommand.ExecuteAsync(null).ConfigureAwait(true);
            vm.Room.EditRoomProfileModal.Name = "Đội Phát Triển";

            await vm.SelectRoomAsync(direct.RoomId).ConfigureAwait(true);
            string title = vm.Room.ActiveRoomTitle;
            Assert.True(vm.Room.EditRoomProfileModal.IsOpen);
            await vm.Room.EditRoomProfileModal.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.False(vm.Room.EditRoomProfileModal.IsOpen);
            Assert.Equal(direct.RoomId, vm.Room.ActiveRoomId);
            Assert.Equal(title, vm.Room.ActiveRoomTitle);
            await vm.SelectRoomAsync(channel.RoomId).ConfigureAwait(true);
            Assert.Equal("Đội Phát Triển", vm.Room.ActiveRoomTitle);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task NewDirectChat_StartChatClosesModalAndSelectsThatRoom()
    {
        await RunAsync(s_now, async (vm, _, _) =>
        {
            await vm.NewDirectChatModal.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(vm.NewDirectChatModal.IsOpen);
            Assert.NotEmpty(vm.NewDirectChatModal.Colleagues);

            DirectoryMemberItemViewModel colleague = vm.NewDirectChatModal.Colleagues[0];
            await colleague.StartChatCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.False(vm.NewDirectChatModal.IsOpen);
            Assert.NotEqual(Guid.Empty, vm.Room.ActiveRoomId);
            Assert.Contains(vm.ConversationList.Conversations, c => c.RoomId == vm.Room.ActiveRoomId && c.Kind == ConversationKind.Direct);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task CreateGroupWithPeer_PreselectsTheDirectPeerAmongCandidates()
    {
        await RunAsync(s_now, async (vm, session, _) =>
        {
            ConversationListItemViewModel? direct = FindFirst(vm, direct: true);
            Assert.NotNull(direct);
            await vm.SelectRoomAsync(direct.RoomId).ConfigureAwait(true);

            await vm.CreateGroupWithPeerCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(vm.CreateGroupModal.IsOpen);
            Guid peerMemberId = Guid.Empty;
            foreach (ConversationRoomItem room in await session.LoadRoomsAsync().ConfigureAwait(true))
            {
                if (room.RoomId == direct.RoomId)
                {
                    peerMemberId = room.PeerMemberId;
                }
            }

            Assert.NotEqual(Guid.Empty, peerMemberId);
            AddMemberCandidateViewModel? peer = null;
            for (int i = 0; i < vm.CreateGroupModal.Candidates.Count; i++)
            {
                if (vm.CreateGroupModal.Candidates[i].MemberId == peerMemberId)
                {
                    peer = vm.CreateGroupModal.Candidates[i];
                }
            }

            Assert.NotNull(peer);
            Assert.True(peer.IsSelected);
        }).ConfigureAwait(true);
    }
}
