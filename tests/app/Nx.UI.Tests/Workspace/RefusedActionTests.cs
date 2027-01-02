// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer.Dialogs;
using Nx.UI.ViewModels.Workspace.Conversations.Labels;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Nx.UI.ViewModels.Workspace.Notices;
using Nx.UI.ViewModels.Workspace.Rooms.Board;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.Rooms.Members;
using Xunit;
using Nx.UI.ViewModels.Workspace.Profile;

// The switches below name the actions they serve; the discard arm is the last of them.
#pragma warning disable IDE0072

namespace Nx.UI.Tests.Workspace;

/// <summary>An action the server refuses or does not answer: it says which, and nothing changes as if it was done.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RefusedActionTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000a701");
    private static readonly Guid s_self = Guid.Parse("01930000-0000-7000-8000-00000000a702");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000a703");
    private static readonly Guid s_item = Guid.Parse("01930000-0000-7000-8000-00000000a704");

    /// <summary>The actions of a room, a member, a profile and a label.</summary>
    public enum Act
    {
        ClearHistory,
        Leave,
        Delete,
        SetRole,
        RemoveMember,
        AddMembers,
        BoardCreate,
        BoardDelete,
        QuickBoard,
        QuickLabel,
        SendFriendRequest,
        CancelFriendRequest,
        AcceptFriendRequest,
        RejectFriendRequest,
        SaveProfile,
        UploadPicture,
        SaveLabel,
        DeleteLabel,
        DirectChat,
        DirectoryAccept,
        DirectoryCancel,
    }

    public static TheoryData<Act, bool> Cases()
    {
        TheoryData<Act, bool> cases = [];
        foreach (Act act in Enum.GetValues<Act>())
        {
            cases.Add(act, false);
            cases.Add(act, true);
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Action_RefusedOrUnanswered_SaysWhichAndChangesNothing(Act act, bool timesOut)
    {
        LocalizationService loc = new();
        Scene scene = await Scene.BuildAsync(act, Failing(timesOut), loc).ConfigureAwait(true);

        await scene.Run().ConfigureAwait(true);

        // A refusal of the label form keeps the words it had; a chat that is not opened carries no reason.
        string refused = act switch
        {
            Act.DirectChat => loc.ActionFailedNotice,
            Act.Leave => loc.DangerLeaveRefusedNotice,
            _ => loc.OmnichannelErrorNoPermission,
        };
        Assert.Equal(timesOut ? loc.ActionUnconfirmedNotice : refused, scene.Text());
        Assert.True(scene.Unchanged());
    }

    [Theory]
    [InlineData(Act.AddMembers)]
    [InlineData(Act.QuickBoard)]
    [InlineData(Act.SaveProfile)]
    public async Task Action_AnsweredAfterItsPlaceWasLeft_IsNotShownThere(Act act)
    {
        TaskCompletionSource<OpStatus> answer = new();
        Scene scene = await Scene.BuildAsync(act, answer.Task, new LocalizationService()).ConfigureAwait(true);
        Task run = scene.Run();

        scene.Leave();
        answer.SetResult(OpStatus.Forbidden);
        await run.ConfigureAwait(true);

        Assert.Empty(scene.Text());
        Assert.True(scene.Unchanged());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectoryFriendRequest_RefusedOrUnanswered_SaysSoInTheDialogNotInTheChatBanner(bool timesOut)
    {
        WorkspaceViewModel vm = await OpenWorkspaceAsync(session =>
        {
            DirectoryStub.Answers(session, [new ConversationMemberItem { MemberId = s_other, DisplayName = "Anna" }]);
            _ = session.Contacts.SendFriendRequestAsync(default, default!, default!).ReturnsForAnyArgs(
                async _ => (await Failing(timesOut).ConfigureAwait(true), Guid.Empty, false));
        }).ConfigureAwait(true);
        await vm.NewDirectChatDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

        await vm.NewDirectChatDialog.Colleagues.Single().AddFriendCommand.ExecuteAsync(null).ConfigureAwait(true);

        LocalizationService loc = new();
        Assert.Equal(timesOut ? loc.ActionUnconfirmedNotice : loc.OmnichannelErrorNoPermission, vm.NewDirectChatDialog.Notice.Text);
        Assert.Empty(vm.Room.Relationship.Notice.Text);
    }

    [Fact]
    public async Task LeavingARoom_RefusedAfterAnotherRoomWasOpened_SaysSoOutsideThatRoom()
    {
        ConversationRoomItem other = Room() with { RoomId = Guid.CreateVersion7(), Title = "Other" };
        TaskCompletionSource<OpStatus> answer = new();
        WorkspaceViewModel vm = await OpenWorkspaceAsync(
            session => _ = session.RoomPreferences.LeaveRoomAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(answer.Task),
            Room(),
            other).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await vm.SelectRoomAsync(s_roomId).ConfigureAwait(true);
        Task leave = vm.Room.RoomActions.LeaveCommand.ThenConfirmAsync(vm.Room.RoomActions.Confirmation);

        await vm.SelectRoomAsync(other.RoomId).ConfigureAwait(true);
        vm.Room.RoomActions.Confirmation.CloseCommand.Execute(null);
        answer.SetResult(OpStatus.Forbidden);
        await leave.ConfigureAwait(true);

        Assert.Empty(vm.Room.RoomActions.Confirmation.Notice.Text);
        Assert.Equal(new LocalizationService().DangerLeaveRefusedNotice, vm.ActionBanner.Text);
        Assert.Equal(2, vm.ConversationList.Conversations.Count);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task LeavingARoom_RefusedWhileTheNextRoomLoads_SaysSoOutsideThatRoom(bool loadFails, bool relationship)
    {
        ConversationRoomItem chat = Room() with { Kind = ConversationKind.Direct, PeerMemberId = s_other };
        ConversationRoomItem other = Room() with { RoomId = Guid.CreateVersion7(), Title = "Other" };
        TaskCompletionSource<OpStatus> answer = new();
        TaskCompletionSource<IReadOnlyList<ConversationMemberItem>> members = new();
        WorkspaceViewModel vm = await OpenWorkspaceAsync(
            session =>
            {
                _ = session.RoomPreferences.LeaveRoomAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(answer.Task);
                _ = session.Contacts.SendFriendRequestAsync(default, default!, default!).ReturnsForAnyArgs(
                    async _ => (await answer.Task.ConfigureAwait(true), Guid.Empty, false));
                _ = session.LoadMembersAsync(other.RoomId, Arg.Any<CancellationToken>()).Returns(members.Task);
            },
            relationship ? chat : Room(),
            other).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await vm.SelectRoomAsync(s_roomId).ConfigureAwait(true);
        ActionNotice notice = relationship ? vm.Room.Relationship.Notice : vm.Room.RoomActions.Confirmation.Notice;
        Task action = relationship
            ? vm.Room.Relationship.SendStrangerFriendRequestCommand.ExecuteAsync(null)
            : vm.Room.RoomActions.LeaveCommand.ThenConfirmAsync(vm.Room.RoomActions.Confirmation);

        Task open = vm.SelectRoomAsync(other.RoomId);
        vm.Room.RoomActions.Confirmation.CloseCommand.Execute(null);
        answer.SetResult(OpStatus.Forbidden);
        await action.ConfigureAwait(true);

        Assert.Empty(notice.Text);
        LocalizationService loc = new();
        Assert.Equal(relationship ? loc.OmnichannelErrorNoPermission : loc.DangerLeaveRefusedNotice, vm.ActionBanner.Text);
        if (loadFails)
        {
            members.SetException(new TimeoutException());
            _ = await Assert.ThrowsAsync<TimeoutException>(() => open).ConfigureAwait(true);
        }
        else
        {
            members.SetResult([]);
            await open.ConfigureAwait(true);
        }

        Assert.Empty(notice.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectChatFromContacts_RefusedOrUnanswered_SaysSo(bool timesOut)
    {
        WorkspaceViewModel vm = await OpenWorkspaceAsync(session =>
        {
            _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(
                new ContactsSnapshot { Friends = [new FriendContactItem { MemberId = s_other, DisplayName = "Anna", Email = "a@example.test" }] }));
            _ = session.RoomDirectory.OpenDirectConversationAsync(default).ReturnsForAnyArgs(_ => timesOut
                ? Task.FromException<ConversationRoomItem?>(new TimeoutException())
                : Task.FromResult<ConversationRoomItem?>(null));
        }).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await vm.Contacts.RefreshAsync().ConfigureAwait(true);

        await vm.Contacts.Friends.FriendGroups.Single().Items.Single().OpenChatCommand.ExecuteAsync(null).ConfigureAwait(true);

        LocalizationService loc = new();
        Assert.Equal(timesOut ? loc.ActionUnconfirmedNotice : loc.ActionFailedNotice, vm.ActionBanner.Text);
    }

    [Fact]
    public async Task BoardItemStoredAfterARoomSwitch_LeavesNoDraftBehind()
    {
        TaskCompletionSource<OpStatus> answer = new();
        IWorkspaceSession session = TestSessions.Substitute();
        _ = session.RoomBoard.UpsertRoomBoardItemAsync(default, default, default, default!, default!, default, default).ReturnsForAnyArgs(
            async _ => (await answer.Task.ConfigureAwait(true), (RoomBoardEntryItem?)new RoomBoardEntryItem { ItemId = s_item, RoomId = s_roomId, AuthorId = s_self, Title = "Draft", Content = string.Empty, AuthorName = "Me" }));
        FakeActiveRoomContext context = new() { ActiveRoomId = s_roomId, ActiveRoom = Room() };
        RoomBoardViewModel vm = new(session.RoomBoard, new LocalizationService(), new FakeTimeProvider(), context) { NewItemTitle = "Draft" };
        Task create = vm.CreateCommand.ExecuteAsync(null);

        context.ActiveRoomId = Guid.CreateVersion7();
        answer.SetResult(OpStatus.Ok);
        await create.ConfigureAwait(true);

        Assert.Empty(vm.NewItemTitle);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeaveFromContacts_RefusedOrUnanswered_KeepsTheRoomAndSaysSo(bool timesOut)
    {
        WorkspaceViewModel vm = await OpenWorkspaceAsync(
            session => _ = session.RoomPreferences.LeaveRoomAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(_ => Failing(timesOut))).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        int rooms = vm.ConversationList.Conversations.Count;

        await vm.Contacts.Groups.JoinedGroups.Single().LeaveGroupCommand.ThenConfirmAsync(vm.Room.RoomActions.Confirmation).ConfigureAwait(true);

        LocalizationService loc = new();
        Assert.Equal(timesOut ? loc.ActionUnconfirmedNotice : loc.DangerLeaveRefusedNotice, vm.Room.RoomActions.Confirmation.Notice.Text);
        Assert.True(vm.Room.RoomActions.Confirmation.IsOpen);
        Assert.Equal(rooms, vm.ConversationList.Conversations.Count);
    }

    [Fact]
    public async Task ManualUnread_Refused_SaysSoInTheInbox()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        _ = session.CustomerConversations.SetOmnichannelManualUnreadAsync(ChannelVmFixture.Room, Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Forbidden));
        _ = session.ChannelAccounts.IsChannelAccountManager(Arg.Any<Guid>()).Returns(true);
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(session.LoadCachedRoomsAsync(CancellationToken.None));
        WorkspaceViewModel vm = NewWorkspace(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);

            await vm.ConversationList.ToggleConversationUnreadCommand.ExecuteAsync(ChannelVmFixture.Room).ConfigureAwait(true);

            Assert.True(vm.CustomerInfo.HasOmnichannelError);
            Assert.False(vm.ConversationList.Notice.HasText);
        }
    }

    [Fact]
    public async Task ManualUnread_Unanswered_SaysThatItIsNotKnown()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        _ = session.CustomerConversations.SetOmnichannelManualUnreadAsync(ChannelVmFixture.Room, Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<OpStatus>(new TimeoutException()));
        _ = session.ChannelAccounts.IsChannelAccountManager(Arg.Any<Guid>()).Returns(true);
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(session.LoadCachedRoomsAsync(CancellationToken.None));
        WorkspaceViewModel vm = NewWorkspace(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);

            await vm.ConversationList.ToggleConversationUnreadCommand.ExecuteAsync(ChannelVmFixture.Room).ConfigureAwait(true);

            Assert.Equal(new LocalizationService().ActionUnconfirmedNotice, vm.ConversationList.Notice.Text);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MarkAllRead_WithOneRefusedOrUnansweredRoomOfThree_KeepsItsUnreadCount(bool timesOut)
    {
        ConversationRoomItem[] rooms = [.. Enumerable.Range(1, 3).Select(n => Room() with { RoomId = Guid.CreateVersion7(), UnreadCount = n, LastSeq = n })];
        WorkspaceViewModel vm = await OpenWorkspaceAsync(
            session =>
            {
                _ = session.MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
                _ = session.MarkReadAsync(rooms[1].RoomId, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(_ => Failing(timesOut));
            },
            rooms).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        await vm.ConversationList.MarkAllConversationsReadCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.ConversationList.MarkAllFailed);
        int[] unread = [.. rooms.Select(r => vm.ConversationList.Conversations.Single(c => c.RoomId == r.RoomId).UnreadCount)];
        Assert.Equal([0, 2, 0], unread);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpeningARoom_WhoseMarkReadIsRefusedOrUnanswered_KeepsTheUnreadCountAndSaysNothing(bool timesOut)
    {
        ConversationRoomItem room = Room() with { UnreadCount = 2, LastSeq = 2 };
        // Refused from the start: the first load already shows the room and tries to mark it read.
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(_ => Failing(timesOut));
        WorkspaceViewModel vm = NewWorkspace(session);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await vm.InitializeAsync().ConfigureAwait(true);

        await vm.SelectRoomAsync(s_roomId).ConfigureAwait(true);

        Assert.Equal(2, vm.ConversationList.Conversations.Single().UnreadCount);
        Assert.False(vm.ActionBanner.HasText);
    }

    private static Task<OpStatus> Failing(bool timesOut)
        => timesOut ? Task.FromException<OpStatus>(new TimeoutException()) : Task.FromResult(OpStatus.Forbidden);

    private static ConversationRoomItem Room() => new()
    {
        RoomId = s_roomId,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PrivateChannel,
        Title = "Team",
    };

    private static WorkspaceViewModel NewWorkspace(IWorkspaceSession session)
        => new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), new FakeTimeProvider(), static () => { });

    private static async Task<WorkspaceViewModel> OpenWorkspaceAsync(Action<IWorkspaceSession> arrange, params ConversationRoomItem[] rooms)
    {
        ConversationRoomItem[] listed = rooms.Length == 0 ? [Room()] : rooms;
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(listed));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(listed));
        WorkspaceViewModel vm = NewWorkspace(session);
        await vm.InitializeAsync().ConfigureAwait(true);
        arrange(session);
        return vm;
    }

    // One action, set up on the view model that owns it and answered by <c>answer</c>.
    private sealed class Scene
    {
        public required Func<Task> Run { get; init; }

        public required Func<string> Text { get; init; }

        public required Func<bool> Unchanged { get; init; }

        public Action Leave { get; init; } = static () => { };

        public static async Task<Scene> BuildAsync(Act act, Task<OpStatus> answer, LocalizationService loc)
        {
            IWorkspaceSession session = TestSessions.Substitute();
            ServerAccountDescriptor account = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions).Account;
            _ = session.Account.Returns(account);
            FakeActiveRoomContext context = new() { ActiveRoomId = s_roomId, ActiveRoom = Room() };
            return act switch
            {
                Act.ClearHistory or Act.Leave or Act.Delete => RoomAction(act, session, answer, loc, context),
                Act.SetRole or Act.RemoveMember => Member(act, session, answer, loc, context),
                Act.AddMembers => await AddMembersAsync(session, answer, loc).ConfigureAwait(true),
                Act.BoardCreate or Act.BoardDelete => await BoardAsync(act, session, answer, loc, context).ConfigureAwait(true),
                Act.QuickBoard => QuickBoard(session, answer, loc, context),
                Act.QuickLabel => QuickLabel(session, answer, loc),
                Act.SendFriendRequest or Act.CancelFriendRequest or Act.AcceptFriendRequest or Act.RejectFriendRequest => Banner(act, session, answer, loc),
                Act.SaveProfile or Act.UploadPicture => await ProfileAsync(act, session, answer, loc).ConfigureAwait(true),
                Act.SaveLabel or Act.DeleteLabel => Label(act, session, answer, loc),
                Act.DirectChat or Act.DirectoryAccept or Act.DirectoryCancel or _
                    => await DirectoryAsync(act, session, answer, loc).ConfigureAwait(true),
            };
        }

        private static Scene RoomAction(Act act, IWorkspaceSession session, Task<OpStatus> answer, LocalizationService loc, FakeActiveRoomContext context)
        {
            _ = session.RoomPreferences.ClearRoomHistoryAsync(default, default).ReturnsForAnyArgs(_ => answer);
            _ = session.RoomPreferences.LeaveRoomAsync(default).ReturnsForAnyArgs(_ => answer);
            _ = session.RoomManagement.DeleteRoomAsync(default).ReturnsForAnyArgs(_ => answer);
            // Only an owner is offered "dissolve".
            context.ActiveRoom = context.ActiveRoom! with { MyRole = RoomMemberRole.Owner };
            int changes = 0;
            RoomActionsViewModel vm = new(
                session,
                loc,
                new FakeTimeProvider(),
                context,
                context.Find,
                static () => true,
                static () => false,
                static () => false,
                static _ => { },
                static () => { },
                _ => changes++,
                _ =>
                {
                    changes++;
                    return Task.CompletedTask;
                });
            return new Scene
            {
                Run = () => (act switch
                {
                    Act.ClearHistory => vm.ClearHistoryCommand,
                    Act.Leave => vm.LeaveCommand,
                    _ => vm.DeleteCommand,
                }).ThenConfirmAsync(vm.Confirmation),
                Text = () => vm.Confirmation.Notice.Text,
                Unchanged = () => changes == 0,
            };
        }

        private static Scene Member(Act act, IWorkspaceSession session, Task<OpStatus> answer, LocalizationService loc, FakeActiveRoomContext context)
        {
            _ = session.RoomManagement.SetRoomMemberRoleAsync(default, default, default).ReturnsForAnyArgs(_ => answer);
            _ = session.RoomManagement.RemoveRoomMemberAsync(default, default).ReturnsForAnyArgs(_ => answer);
            RoomMembersViewModel vm = new(
                session,
                loc,
                context,
                static () => s_self,
                static () => true,
                static _ => Task.CompletedTask,
                static _ => null,
                static (_, _) => { },
                static _ => { });
            vm.ShowRows(s_roomId, [new ConversationMemberItem { MemberId = s_other, DisplayName = "Anna", Role = RoomMemberRole.Member }], callerIsAdmin: true);
            RoomMemberEntryViewModel entry = vm.Entries[0];
            return new Scene
            {
                Run = () => (act == Act.SetRole ? entry.PromoteAdminCommand : entry.RemoveFromRoomCommand).ExecuteAsync(null),
                Text = () => vm.Notice.Text,
                Unchanged = () => ReferenceEquals(vm.Entries.Single(), entry),
            };
        }

        private static async Task<Scene> AddMembersAsync(IWorkspaceSession session, Task<OpStatus> answer, LocalizationService loc)
        {
            DirectoryStub.Answers(session, [new ConversationMemberItem { MemberId = s_other, DisplayName = "Anna" }]);
            _ = session.RoomManagement.AddRoomMembersAsync(default, default!).ReturnsForAnyArgs(_ => answer);
            int added = 0;
            AddRoomMembersDialogViewModel vm = new(
                session,
                loc,
                static () => true,
                static () => s_roomId,
                static id => new ConversationRoomItem { RoomId = id, Section = WorkspaceSection.InternalChat, Kind = ConversationKind.PublicChannel, Title = "Team" },
                static () => s_self,
                static () => [],
                _ =>
                {
                    added++;
                    return Task.CompletedTask;
                });
            await vm.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            vm.Candidates.Single().IsSelected = true;
            bool left = false;
            return new Scene
            {
                Run = () => vm.ConfirmCommand.ExecuteAsync(null),
                Text = () => vm.Notice.Text,
                Unchanged = () => added == 0 && (left || (vm.IsOpen && vm.SelectedCount == 1)),
                Leave = () =>
                {
                    left = true;
                    vm.CloseCommand.Execute(null);
                },
            };
        }

        private static async Task<Scene> BoardAsync(Act act, IWorkspaceSession session, Task<OpStatus> answer, LocalizationService loc, FakeActiveRoomContext context)
        {
            _ = session.RoomBoard.LoadRoomBoardItemsAsync(default).ReturnsForAnyArgs(
                [new RoomBoardEntryItem { ItemId = s_item, RoomId = s_roomId, AuthorId = s_other, Title = "Old", Content = string.Empty, AuthorName = "Anna" }]);
            _ = session.RoomBoard.UpsertRoomBoardItemAsync(default, default, default, default!, default!, default, default)
                .ReturnsForAnyArgs(async _ => (await answer.ConfigureAwait(true), (RoomBoardEntryItem?)null));
            _ = session.RoomBoard.DeleteRoomBoardItemAsync(default, default).ReturnsForAnyArgs(_ => answer);
            RoomBoardViewModel vm = new(session.RoomBoard, loc, new FakeTimeProvider(), context);
            await vm.ReloadAsync(s_roomId).ConfigureAwait(true);
            vm.NewItemTitle = "Draft";
            return new Scene
            {
                Run = () => act == Act.BoardCreate ? vm.CreateCommand.ExecuteAsync(null) : vm.Items[0].DeleteCommand.ExecuteAsync(null),
                Text = () => vm.Notice.Text,
                Unchanged = () => vm.NewItemTitle == "Draft" && vm.Items.Count == 1,
            };
        }

        private static Scene QuickBoard(IWorkspaceSession session, Task<OpStatus> answer, LocalizationService loc, FakeActiveRoomContext context)
        {
            _ = session.RoomBoard.UpsertRoomBoardItemAsync(default, default, default, default!, default!, default, default)
                .ReturnsForAnyArgs(async _ => (await answer.ConfigureAwait(true), (RoomBoardEntryItem?)null));
            int posted = 0;
            QuickBoardDialogViewModel vm = new(
                session.RoomBoard,
                loc,
                new FakeTimeProvider(),
                context,
                _ => context.ActiveRoom,
                static () => true,
                static () => { },
                static _ => Task.CompletedTask,
                () => _ =>
                {
                    posted++;
                    return Task.CompletedTask;
                });
            vm.OpenNoteCommand.Execute(null);
            vm.Title = "Draft";
            bool left = false;
            return new Scene
            {
                Run = () => vm.ConfirmCommand.ExecuteAsync(null),
                Text = () => vm.Notice.Text,
                Unchanged = () => posted == 0 && (left || (vm.IsOpen && vm.Title == "Draft")),
                Leave = () =>
                {
                    left = true;
                    vm.CloseCommand.Execute(null);
                },
            };
        }

        private static Scene QuickLabel(IWorkspaceSession session, Task<OpStatus> answer, LocalizationService loc)
        {
            _ = session.Labels.SetRoomLabelsAsync(default, default!).ReturnsForAnyArgs(_ => answer);
            ConversationLabelManagerViewModel labels = new(session.Labels, loc, static () => [], static () => { });
            labels.ApplyLabels([new ConversationLabelItem { LabelId = s_item, Name = "VIP", RoomIds = [] }]);
            RoomQuickLabelsViewModel vm = new(
                session, loc, Room, labels, labels, static () => true, static _ => { }, static _ => { }, static (_, _) => { });
            vm.Rebuild(Room());
            return new Scene
            {
                Run = () => vm.Items[0].ToggleCommand.ExecuteAsync(null),
                Text = () => vm.Notice.Text,
                Unchanged = () => !vm.Items[0].IsAssigned,
            };
        }

        private static Scene Banner(Act act, IWorkspaceSession session, Task<OpStatus> answer, LocalizationService loc)
        {
            _ = session.Contacts.SendFriendRequestAsync(default, default!, default!).ReturnsForAnyArgs(
                async _ => (await answer.ConfigureAwait(true), Guid.Empty, false));
            _ = session.Contacts.CancelFriendRequestAsync(default).ReturnsForAnyArgs(_ => answer);
            _ = session.Contacts.RespondFriendRequestAsync(default, default).ReturnsForAnyArgs(_ => answer);
            int refreshes = 0;
            ConversationRoomItem chat = Room() with { Kind = ConversationKind.Direct, PeerMemberId = s_other };
            RoomPeerRelationshipViewModel vm = new(
                session,
                loc,
                () => chat,
                static () => true,
                _ => (act switch
                {
                    Act.SendFriendRequest => ContactRelationshipKind.None,
                    Act.CancelFriendRequest => ContactRelationshipKind.PendingOutgoing,
                    _ => ContactRelationshipKind.PendingIncoming,
                }, s_item),
                _ =>
                {
                    refreshes++;
                    return Task.CompletedTask;
                });
            vm.Refresh();
            return new Scene
            {
                Run = () => (act switch
                {
                    Act.SendFriendRequest => vm.SendStrangerFriendRequestCommand,
                    Act.CancelFriendRequest => vm.CancelStrangerRequestCommand,
                    Act.AcceptFriendRequest => vm.AcceptStrangerRequestCommand,
                    _ => vm.RejectStrangerRequestCommand,
                }).ExecuteAsync(null),
                Text = () => vm.Notice.Text,
                Unchanged = () => refreshes == 0,
            };
        }

        private static async Task<Scene> ProfileAsync(Act act, IWorkspaceSession session, Task<OpStatus> answer, LocalizationService loc)
        {
            ServerAccountDescriptor account = session.Account;
            _ = session.Profile.GetMemberProfileAsync(default).ReturnsForAnyArgs(
                (OpStatus.Ok, new MemberProfileModel { MemberId = account.MemberId, DisplayName = "Me" }));
            _ = session.Profile.ReadOwnProfileAsync().ReturnsForAnyArgs(
                (OpStatus.Ok, new MemberProfileModel { MemberId = account.MemberId, DisplayName = "Me" }));
            _ = session.Profile.UpdateOwnProfileAsync(default!, default!, default, default, default, default, default!, default, default)
                .ReturnsForAnyArgs(async _ => (await answer.ConfigureAwait(true), (MemberProfileModel?)null));
            _ = session.Profile.UploadProfileImageAsync(default, default!).ReturnsForAnyArgs(async _ => (await answer.ConfigureAwait(true), Guid.Empty));
            FakeFilePickerService picker = new();
            picker.NextImages.Add(new PickedMediaFile { FileName = "a.png", ContentType = "image/png", Data = [1] });
            ProfileDialogViewModel vm = new(loc, picker, () => session.Profile, () => account);
            await vm.OpenOwnProfileAsync().ConfigureAwait(true);
            if (act == Act.SaveProfile)
            {
                vm.BeginEditCommand.Execute(null);
                vm.Form.EditDisplayName = "Draft";
            }

            bool left = false;
            return new Scene
            {
                Run = () => (act == Act.SaveProfile ? vm.Changes.SaveEditCommand : vm.Changes.UploadAvatarCommand).ExecuteAsync(null),
                Text = () => vm.Notice.Text,
                Unchanged = () => !vm.IsBusy
                    && vm.Card.DisplayName == "Me"
                    && vm.Card.AvatarBytes is null
                    && (left || act != Act.SaveProfile || (vm.IsEditing && vm.Form.EditDisplayName == "Draft")),
                Leave = () =>
                {
                    left = true;
                    vm.CloseCommand.Execute(null);
                },
            };
        }

        private static Scene Label(Act act, IWorkspaceSession session, Task<OpStatus> answer, LocalizationService loc)
        {
            _ = session.Labels.UpsertLabelAsync(default, default!, default, default, default!).ReturnsForAnyArgs(
                async _ => (await answer.ConfigureAwait(true), (ConversationLabelItem?)null));
            _ = session.Labels.DeleteLabelAsync(default).ReturnsForAnyArgs(_ => answer);
            ConversationLabelManagerViewModel vm = new(session.Labels, loc, static () => [], static () => { });
            vm.ApplyLabels([new ConversationLabelItem { LabelId = s_item, Name = "VIP", RoomIds = [] }]);
            if (act == Act.SaveLabel)
            {
                vm.StartCreateLabelCommand.Execute(null);
                vm.DraftName = "Draft";
            }

            return new Scene
            {
                Run = () => act == Act.SaveLabel ? vm.SaveLabelCommand.ExecuteAsync(null) : vm.Items[0].DeleteCommand.ExecuteAsync(null),
                Text = () => act == Act.SaveLabel ? vm.ValidationError : vm.ActionError,
                Unchanged = () => vm.Items.Count == 1 && (act != Act.SaveLabel || (vm.IsEditing && vm.DraftName == "Draft")),
            };
        }

        private static async Task<Scene> DirectoryAsync(Act act, IWorkspaceSession session, Task<OpStatus> answer, LocalizationService loc)
        {
            DirectoryStub.Answers(session, [new ConversationMemberItem { MemberId = s_other, DisplayName = "Anna" }]);
            _ = session.Contacts.CancelFriendRequestAsync(default).ReturnsForAnyArgs(_ => answer);
            _ = session.Contacts.RespondFriendRequestAsync(default, default).ReturnsForAnyArgs(_ => answer);
            int refreshes = 0;
            NewDirectChatDialogViewModel vm = new(
                session,
                loc,
                () => session.Account,
                async (_, _) => await answer.ConfigureAwait(true) == OpStatus.Ok,
                _ => (act switch
                {
                    Act.DirectoryAccept => ContactRelationshipKind.PendingIncoming,
                    Act.DirectoryCancel => ContactRelationshipKind.PendingOutgoing,
                    _ => ContactRelationshipKind.None,
                }, s_item),
                static (_, _) => Task.CompletedTask,
                () =>
                {
                    refreshes++;
                    return Task.CompletedTask;
                });
            await vm.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            DirectoryMemberItemViewModel row = vm.Colleagues.Single();
            return new Scene
            {
                Run = () => (act switch
                {
                    Act.DirectChat => row.StartChatCommand,
                    Act.DirectoryAccept => row.AcceptRequestCommand,
                    _ => row.CancelRequestCommand,
                }).ExecuteAsync(null),
                Text = () => vm.Notice.Text,
                Unchanged = () => vm.IsOpen && refreshes == 0,
            };
        }
    }
}
