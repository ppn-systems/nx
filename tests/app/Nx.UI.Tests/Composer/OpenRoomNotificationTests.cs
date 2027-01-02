// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>
/// What a view shows of the open room follows it: from no room to the first one, between kinds of room and back to no
/// room, every value that changes is raised.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2012:Use ValueTasks correctly", Justification = "NSubstitute arranges Task-returning calls.")]
public sealed class OpenRoomNotificationTests
{
    private static readonly ConversationRoomItem s_direct = EmptyListSession.Chat("Lan", 1) with
    {
        Kind = ConversationKind.Direct,
        PeerMemberId = Guid.Parse("01930000-0000-7000-8000-000000000009"),
    };

    private static readonly ConversationRoomItem s_group = EmptyListSession.Chat("Nhóm dự án", 2) with
    {
        Kind = ConversationKind.PrivateChannel,
        MyRole = RoomMemberRole.Owner,
        IsSharingBlocked = true,
        IsPinned = true,
        IsMuted = true,
        PinnedMessagePreview = "Ghim",
        PinnedMessageId = Guid.Parse("01930000-0000-7000-8000-000000000010"),
        MemberCount = 3,
    };

    private static readonly ConversationRoomItem s_closed = EmptyListSession.Chat("Đã đóng", 3) with { IsClosed = true };

    private static readonly ConversationRoomItem s_overseen = EmptyListSession.Chat("Giám sát", 4) with { IsOverseeReadOnly = true };

    private static readonly ConversationRoomItem s_customer = EmptyListSession.Customer(5) with
    {
        ExternalChannel = ChannelKind.ZaloPersonal,
        IsExternalSendUnavailable = true,
    };

    private static readonly ConversationRoomItem[] s_rooms = [s_direct, s_group, s_closed, s_overseen, s_customer];

    public static TheoryData<int> FirstRooms => [.. Enumerable.Range(0, s_rooms.Length)];

    [Theory]
    [MemberData(nameof(FirstRooms))]
    public Task TheComposer_RaisesEveryValueThatChanged(int first)
        => WalkAsync(first, static vm => vm.MessageComposer);

    [Theory]
    [MemberData(nameof(FirstRooms))]
    public Task TheOpenRoom_RaisesEveryValueThatChanged(int first)
        => WalkAsync(first, static vm => vm.Room);

    [Theory]
    [MemberData(nameof(FirstRooms))]
    public Task TheRelationshipWithThePeer_RaisesEveryValueThatChanged(int first)
        => WalkAsync(first, static vm => vm.Room.Relationship);

    // Each room has its own draft; two that are alike change nothing in the text, though the rooms read it differently.
    [Fact]
    public async Task TheSameDraftInAnotherKindOfRoom_RaisesEveryValueThatChanged()
    {
        EmptyListSession session = new();
        session.Served(s_customer with { IsExternalSendUnavailable = false }, s_group);
        WorkspaceViewModel vm = session.Create();
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            string draft = QuickReplyPlaceholders.ContactName + new string('a', 20_000);
            await vm.SelectRoomAsync(s_group.RoomId).ConfigureAwait(true);
            vm.MessageComposer.ComposerText = draft;
            await vm.SelectRoomAsync(s_customer.RoomId).ConfigureAwait(true);
            vm.MessageComposer.ComposerText = draft;

            ConversationRoomItem[] inTurn = [s_group, s_customer];
            foreach (ConversationRoomItem room in inTurn)
            {
                Task opened = Task.CompletedTask;
                IReadOnlyList<string> changed = ChangeNotifications.AssertAllRaised(
                    vm.MessageComposer,
                    "opening " + room.Title,
                    () => opened = vm.SelectRoomAsync(room.RoomId));
                await opened.ConfigureAwait(true);

                Assert.Equal(draft, vm.MessageComposer.ComposerText);
                Assert.Contains(nameof(MessageComposerViewModel.TextLimitText), changed);
                Assert.Contains(nameof(MessageComposerViewModel.HasPlaceholderNotice), changed);
            }
        }
    }

    // Opens the room first with nothing open, then each of the others, then removes them until none is left.
    private static async Task WalkAsync<T>(int first, Func<WorkspaceViewModel, T> watched)
        where T : class, INotifyPropertyChanged
    {
        EmptyListSession session = new();
        session.Served(s_rooms);
        // The customer room offers markers to an agent who may assign, so that right is one of the values that change.
        session.Rights(OmnichannelPermissions.Assign);
        WorkspaceViewModel vm = session.Create();
        await using (vm.ConfigureAwait(true))
        {
            // A phone shows the list first: the rooms are there and none of them is open.
            vm.Navigation.IsCompactLayout = true;
            await vm.InitializeAsync().ConfigureAwait(true);
            vm.Navigation.IsCompactLayout = false;
            Assert.False(vm.Room.HasSelectedRoom);
            T source = watched(vm);

            List<ConversationRoomItem> order = [s_rooms[first], .. s_rooms.Where((_, i) => i != first), s_rooms[first]];
            foreach (ConversationRoomItem room in order)
            {
                Task opened = Task.CompletedTask;
                _ = ChangeNotifications.AssertAllRaised(source, "opening " + room.Title, () => opened = vm.SelectRoomAsync(room.RoomId));
                await opened.ConfigureAwait(true);
                Assert.Equal(room.RoomId, vm.Room.ActiveRoomId);
                vm.MessageComposer.ComposerText = "chào";
            }

            // The open room is removed last but one of each kind, so the final removal leaves nothing open.
            foreach (ConversationRoomItem room in order.Skip(1))
            {
                _ = ChangeNotifications.AssertAllRaised(
                    source,
                    "removing " + room.Title,
                    () => session.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(room.RoomId, false));
            }

            Assert.False(vm.Room.HasSelectedRoom);
        }
    }
}
