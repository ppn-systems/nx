// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer.Dialogs;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Nx.UI.ViewModels.Workspace.Omnichannel.Assignment;
using Nx.UI.ViewModels.Workspace.Omnichannel.Contacts;
using Nx.UI.ViewModels.Workspace.Rooms.Board;
using Nx.UI.ViewModels.Workspace.Rooms.Members;
using Xunit;

namespace Nx.UI.Tests.Workspace;

/// <summary>A dialog or panel filled for one conversation acts on that conversation, or sends nothing.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; workspaces are disposed via await using.")]
public sealed class DialogConversationTests
{
    private static readonly Guid s_customerA = ChannelVmFixture.Room;
    private static readonly Guid s_customerB = Guid.Parse("01930000-0000-7000-8000-00000000fa02");
    private static readonly Guid s_groupA = Guid.Parse("01930000-0000-7000-8000-00000000fa03");
    private static readonly Guid s_groupB = Guid.Parse("01930000-0000-7000-8000-00000000fa04");
    private static readonly Guid s_contactB = Guid.Parse("01930000-0000-7000-8000-00000000fa05");
    private static readonly Guid s_agent = Guid.Parse("01930000-0000-7000-8000-00000000fa06");
    private static readonly Guid s_member = Guid.Parse("01930000-0000-7000-8000-00000000fa07");
    private static readonly Guid s_colleague = Guid.Parse("01930000-0000-7000-8000-00000000fa08");
    private static readonly Guid s_item = Guid.Parse("01930000-0000-7000-8000-00000000fa09");

    private static ConversationRoomItem Customer(Guid room, Guid contact, string title, IReadOnlyList<Guid> assignees) => new()
    {
        RoomId = room,
        Section = WorkspaceSection.Omnichannel,
        Kind = ConversationKind.ExternalCustomer,
        ExternalChannel = ChannelKind.ZaloPersonal,
        Title = title,
        ChannelContactId = contact,
        AssigneeMemberIds = assignees,
        LastSeq = 1,
        LastActivityAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero),
    };

    private static ConversationRoomItem Group(Guid room, string title) => new()
    {
        RoomId = room,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PrivateChannel,
        Title = title,
        MyRole = RoomMemberRole.Owner,
        MemberPermissions = RoomMemberPermissions.All,
        LastSeq = 1,
        LastActivityAtUtc = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero),
    };

    private static IWorkspaceSession CreateSession()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Create(new HashSet<string>
        {
            "omnichannel.conversation.read",
            "omnichannel.conversation.handle",
            "omnichannel.conversation.assign",
            "omnichannel.note.write",
        }));
        ServerAccountDescriptor account = session.Account with { EffectivePermissions = new HashSet<string> { "chat.room.manage_members" } };
        _ = session.Account.Returns(account);
        IReadOnlyList<ConversationRoomItem> rooms =
        [
            Customer(s_customerA, ChannelVmFixture.Contact, "Lan", [s_agent]),
            Customer(s_customerB, s_contactB, "Hoa", []),
            Group(s_groupA, "Nhóm A"),
            Group(s_groupB, "Nhóm B"),
        ];
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.ChannelAccounts.LoadChannelAccountNoticesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChannelAccountNoticeItem>>([]));
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>(
        [
            new ConversationMemberItem { MemberId = ChannelSessionFixture.Me, DisplayName = "Tôi", Role = RoomMemberRole.Owner },
            new ConversationMemberItem { MemberId = s_member, DisplayName = "Tùng", Role = RoomMemberRole.Member },
        ]));
        DirectoryStub.Answers(session, [new ConversationMemberItem { MemberId = s_colleague, DisplayName = "Anna" }]);
        _ = session.RoomBoard.LoadRoomBoardItemsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call => Task.FromResult<IReadOnlyList<RoomBoardEntryItem>>(
            [new RoomBoardEntryItem { ItemId = s_item, RoomId = call.Arg<Guid>(), AuthorId = s_member, AuthorName = "A", Title = "t" }]));
        _ = session.RoomBoard.UpsertRoomBoardItemAsync(default, default, default, default!, default!, default, default)
            .ReturnsForAnyArgs(Task.FromResult<(OpStatus, RoomBoardEntryItem?)>((
                OpStatus.Ok,
                new RoomBoardEntryItem { ItemId = s_item, RoomId = s_groupA, AuthorId = s_member, AuthorName = "A", Title = "t" })));
        _ = session.SendMessageAsync(default, default, default!, default, default, default!, default, default!)
            .ReturnsForAnyArgs(call => Task.FromResult(new ChatMessageItem
            {
                MessageId = Guid.NewGuid(),
                RoomId = call.ArgAt<Guid>(0),
                RoomSeq = 2,
                SenderId = ChannelSessionFixture.Me,
                SenderName = "Tôi",
                ClientMessageId = call.ArgAt<Guid>(1),
                Body = call.ArgAt<string>(2),
                IsMine = true,
                DeliveryState = MessageDeliveryState.Sent,
            }));
        return session;
    }

    private static async Task RunAsync(Guid openedIn, Func<WorkspaceViewModel, IWorkspaceSession, Task> body)
    {
        IWorkspaceSession session = CreateSession();
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.SelectRoomAsync(openedIn).ConfigureAwait(true);
            await body(vm, session).ConfigureAwait(true);
        }
    }

    private static Task AssertSentOnceToAsync(IWorkspaceSession session, Guid room, bool isNote = false)
    {
        object?[] sent = Assert.Single(
            session.ReceivedCalls(),
            static c => c.GetMethodInfo().Name == nameof(IWorkspaceSession.SendMessageAsync)).GetArguments();
        Assert.Equal(room, sent[0]);
        Assert.Equal(isNote, sent[4]);
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Merge_AnotherConversationShown_ClosesThePanelAndSendsNothing(bool onTheConfirmStep)
        => RunAsync(s_customerA, async (vm, session) =>
        {
            OmnichannelMergeViewModel merge = vm.CustomerInfo.OmnichannelMerge;
            merge.OpenMergeCustomerCommand.Execute(null);
            merge.ToggleMergeCandidateCommand.Execute(Assert.Single(merge.MergeCandidates));
            if (onTheConfirmStep)
            {
                await merge.ConfirmMergeCustomersCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.True(merge.IsConfirming);
            }

            await vm.SelectRoomAsync(s_customerB).ConfigureAwait(true);
            Assert.False(merge.IsOpen);
            Assert.Equal(0, merge.SelectedCount);
            await merge.ConfirmMergeCustomersCommand.ExecuteAsync(null).ConfigureAwait(true);
            await merge.ConfirmMergeCustomersCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.CustomerContacts.DidNotReceiveWithAnyArgs().MergeOmnichannelCustomersAsync(default, default!).ConfigureAwait(true);
        });

    [Fact]
    public Task Assignment_RowsOfTheConversationBefore_SendNothing()
        => RunAsync(s_customerA, async (vm, session) =>
        {
            OmnichannelAssignmentViewModel assignment = vm.CustomerInfo.OmnichannelAssignment;
            await assignment.OpenPickerCommand.ExecuteAsync(null).ConfigureAwait(true);
            OmnichannelAssigneeOptionViewModel candidate = assignment.Candidates.First(static c => c.MemberId == s_colleague);
            OmnichannelAssignedAgentItemViewModel agent = Assert.Single(assignment.AssignedAgents);

            await vm.SelectRoomAsync(s_customerB).ConfigureAwait(true);
            Assert.Empty(assignment.Candidates);
            await candidate.SelectCommand.ExecuteAsync(null).ConfigureAwait(true);
            await agent.RemoveCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.CustomerConversations.DidNotReceiveWithAnyArgs().SetOmnichannelAssigneesAsync(default, default!).ConfigureAwait(true);
        });

    [Fact]
    public Task AddMembers_AnotherRoomShown_AddsToTheRoomTheDialogWasOpenedFor()
        => RunAsync(s_groupA, async (vm, session) =>
        {
            AddRoomMembersDialogViewModel add = vm.Room.AddMembersDialog;
            await add.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            add.Candidates.Single().IsSelected = true;

            await vm.SelectRoomAsync(s_groupB).ConfigureAwait(true);
            await add.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.RoomManagement.Received(1).AddRoomMembersAsync(s_groupA, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await session.RoomManagement.DidNotReceive().AddRoomMembersAsync(s_groupB, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NoteAndReminder_AnotherRoomShown_AreStoredAndAnnouncedInTheirOwnRoom(bool reminder)
        => RunAsync(s_groupA, async (vm, session) =>
        {
            if (reminder)
            {
                vm.MessageComposer.QuickBoardDialog.OpenReminderCommand.Execute(null);
            }
            else
            {
                vm.MessageComposer.QuickBoardDialog.OpenNoteCommand.Execute(null);
            }

            vm.MessageComposer.QuickBoardDialog.Title = "Nhắc";

            await vm.SelectRoomAsync(s_groupB).ConfigureAwait(true);
            await vm.MessageComposer.QuickBoardDialog.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.RoomBoard.Received(1).UpsertRoomBoardItemAsync(
                Guid.Empty, s_groupA, reminder ? RoomBoardItemKind.Reminder : RoomBoardItemKind.Note, "Nhắc", string.Empty,
                Arg.Any<DateTimeOffset?>(), true, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            await AssertSentOnceToAsync(session, s_groupA).ConfigureAwait(true);
        });

    [Fact]
    public Task Poll_AnotherRoomShown_IsSentToTheRoomItWasWrittenFor()
        => RunAsync(s_groupA, async (vm, session) =>
        {
            vm.MessageComposer.OpenCreatePollCommand.Execute(null);
            vm.MessageComposer.PollDialog.Question = "Giờ nào?";
            vm.MessageComposer.PollDialog.Options[0].Text = "Sáng";
            vm.MessageComposer.PollDialog.Options[1].Text = "Chiều";

            await vm.SelectRoomAsync(s_groupB).ConfigureAwait(true);
            await vm.MessageComposer.PollDialog.ConfirmCreateCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.Polls.Received(1).CreatePollAsync(s_groupA, Arg.Any<Guid>(), Arg.Any<NewPoll>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await session.Polls.ReceivedWithAnyArgs(1).CreatePollAsync(default, default, default!, default).ConfigureAwait(true);
            _ = await session.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default, default!, default, default, default!, default, default!).ConfigureAwait(true);
        });

    [Fact]
    public Task Poll_ForARoomThatLeftTheList_MakesNothingAndStaysOpen()
        => RunAsync(s_groupA, async (vm, session) =>
        {
            CreatePollDialogViewModel poll = FilledPoll(vm);
            await vm.SelectRoomAsync(s_groupB).ConfigureAwait(true);
            session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_groupA, false);

            await poll.ConfirmCreateCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.Polls.DidNotReceiveWithAnyArgs().CreatePollAsync(default, default, default!, default).ConfigureAwait(true);
            Assert.True(poll.IsOpen);
            Assert.Equal(vm.L.PollCreateFailed, poll.ErrorText);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Poll_RefusedOrUnanswered_StaysOpen_AndARetryKeepsTheClientMessageId(bool unanswered)
        => RunAsync(s_groupA, async (vm, session) =>
        {
            List<Guid> ids = [];
            _ = session.Polls.CreatePollAsync(s_groupA, Arg.Any<Guid>(), Arg.Any<NewPoll>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                ids.Add(call.ArgAt<Guid>(1));
                return ids.Count > 1 ? Task.FromResult(OpStatus.Ok)
                    : unanswered ? Task.FromException<OpStatus>(new TimeoutException())
                    : Task.FromResult(OpStatus.Conflict);
            });
            CreatePollDialogViewModel poll = FilledPoll(vm);

            await poll.ConfirmCreateCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(poll.IsOpen);
            Assert.Equal(vm.L.PollCreateFailed, poll.ErrorText);
            Assert.Equal("Giờ nào?", poll.Question);

            await poll.ConfirmCreateCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.False(poll.IsOpen);
            Assert.Equal(2, ids.Count);
            Assert.Equal(ids[0], ids[1]);

            // The next opening is another poll.
            _ = FilledPoll(vm);
            await poll.ConfirmCreateCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.NotEqual(ids[0], ids[2]);
        });

    [Theory]
    [InlineData("question")]
    [InlineData("option")]
    [InlineData("multiple")]
    [InlineData("anonymous")]
    [InlineData("end")]
    public Task Poll_EditedAfterAnUnansweredSend_IsSentUnderANewClientMessageId(string edited)
        => RunAsync(s_groupA, async (vm, session) =>
        {
            List<Guid> ids = [];
            _ = session.Polls.CreatePollAsync(s_groupA, Arg.Any<Guid>(), Arg.Any<NewPoll>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                ids.Add(call.ArgAt<Guid>(1));
                return Task.FromException<OpStatus>(new TimeoutException());
            });
            CreatePollDialogViewModel poll = FilledPoll(vm);
            await poll.ConfirmCreateCommand.ExecuteAsync(null).ConfigureAwait(true);
            switch (edited)
            {
                case "question": poll.Question = "Ngày nào?"; break;
                case "option": poll.Options[1].Text = "Tối"; break;
                case "multiple": poll.IsMultiple = true; break;
                case "anonymous": poll.IsAnonymous = true; break;
                default: poll.SelectedEndIndex = 1; break;
            }

            await poll.ConfirmCreateCommand.ExecuteAsync(null).ConfigureAwait(true);
            await poll.ConfirmCreateCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.NotEqual(ids[0], ids[1]);
            Assert.Equal(ids[1], ids[2]);
        });

    [Fact]
    public Task Poll_AForcedDialogOverACustomerConversation_MakesNothing()
        => RunAsync(s_customerA, async (vm, session) =>
        {
            vm.MessageComposer.PollDialog.Open();
            CreatePollDialogViewModel poll = vm.MessageComposer.PollDialog;
            poll.Question = "Giờ nào?";
            poll.Options[0].Text = "Sáng";
            poll.Options[1].Text = "Chiều";

            await poll.ConfirmCreateCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.Polls.DidNotReceiveWithAnyArgs().CreatePollAsync(default, default, default!, default).ConfigureAwait(true);
        });

    private static CreatePollDialogViewModel FilledPoll(WorkspaceViewModel vm)
    {
        vm.MessageComposer.OpenCreatePollCommand.Execute(null);
        CreatePollDialogViewModel poll = vm.MessageComposer.PollDialog;
        poll.Question = "Giờ nào?";
        poll.Options[0].Text = "Sáng";
        poll.Options[1].Text = "Chiều";
        return poll;
    }

    [Fact]
    public Task ContactCard_OpenedAsAnInternalNote_StaysOneWhenAnotherConversationIsShown()
        => RunAsync(s_customerA, async (vm, session) =>
        {
            vm.MessageComposer.SetInternalNoteModeCommand.Execute(null);
            await vm.MessageComposer.SendContactDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            DirectoryMemberItemViewModel card = vm.MessageComposer.SendContactDialog.Candidates.Single();

            await vm.SelectRoomAsync(s_customerB).ConfigureAwait(true);
            await card.StartChatCommand.ExecuteAsync(null).ConfigureAwait(true);

            await AssertSentOnceToAsync(session, s_customerA, isNote: true).ConfigureAwait(true);
        });

    [Fact]
    public Task ContactCard_AnotherRoomShown_IsSentToTheRoomTheDialogWasOpenedFor()
        => RunAsync(s_groupA, async (vm, session) =>
        {
            await vm.MessageComposer.SendContactDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            DirectoryMemberItemViewModel card = vm.MessageComposer.SendContactDialog.Candidates.Single();

            await vm.SelectRoomAsync(s_groupB).ConfigureAwait(true);
            await card.StartChatCommand.ExecuteAsync(null).ConfigureAwait(true);

            await AssertSentOnceToAsync(session, s_groupA).ConfigureAwait(true);
        });

    [Fact]
    public Task MemberRows_AnotherRoomShown_ActOnTheRoomTheyWereReadFor()
        => RunAsync(s_groupA, async (vm, session) =>
        {
            RoomMemberEntryViewModel row = vm.Room.RoomMembers.Entries.Single(static e => e.MemberId == s_member);

            await vm.SelectRoomAsync(s_groupB).ConfigureAwait(true);
            await row.PromoteAdminCommand.ExecuteAsync(null).ConfigureAwait(true);
            await row.RemoveFromRoomCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.RoomManagement.Received(1).SetRoomMemberRoleAsync(s_groupA, s_member, RoomMemberRole.Moderator, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await session.RoomManagement.Received(1).RemoveRoomMemberAsync(s_groupA, s_member, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        });

    [Fact]
    public Task MemberRows_RedrawnWhileTheNextRoomLoads_DoNotTakeItsMembers()
        => RunAsync(s_customerA, async (vm, session) =>
        {
            // The next room has cached messages and members, and its load has not answered.
            Guid onlyInNext = Guid.NewGuid();
            TaskCompletionSource<IReadOnlyList<ChatMessageItem>> load = new();
            _ = session.LoadCachedMessagesAsync(s_groupB, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>(
                [new ChatMessageItem { MessageId = Guid.NewGuid(), RoomId = s_groupB, RoomSeq = 1, SenderId = onlyInNext, SenderName = "Bình", ClientMessageId = Guid.NewGuid(), Body = "chào" }]));
            _ = session.LoadCachedMembersAsync(s_groupB, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>(
                [new ConversationMemberItem { MemberId = onlyInNext, DisplayName = "Bình" }]));
            _ = session.LoadMessagesAsync(s_groupB, Arg.Any<CancellationToken>()).Returns(load.Task);
            _ = session.LoadMembersAsync(s_groupB, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>(
                [new ConversationMemberItem { MemberId = onlyInNext, DisplayName = "Bình" }]));
            await vm.SelectRoomAsync(s_groupA).ConfigureAwait(true);
            Task selecting = vm.SelectRoomAsync(s_groupB);

            IMemberNameWorkspaceSession names = session;
            _ = names.WithMemberName(Arg.Any<ConversationMemberItem>())
                .Returns(static call => call.Arg<ConversationMemberItem>() with { DisplayName = "Đã xoá" });
            names.MemberNamesChanged += Raise.Event<Action>();

            Assert.DoesNotContain(vm.Room.RoomMembers.Entries, e => e.MemberId == onlyInNext);

            load.SetResult([]);
            await selecting.ConfigureAwait(true);

            RoomMemberEntryViewModel row = Assert.Single(vm.Room.RoomMembers.Entries, e => e.MemberId == onlyInNext);
            await row.RemoveFromRoomCommand.ExecuteAsync(null).ConfigureAwait(true);
            _ = await session.RoomManagement.Received(1).RemoveRoomMemberAsync(s_groupB, onlyInNext, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        });

    [Fact]
    public Task MemberList_ReadForTheRoomBefore_DoesNotReplaceTheOneOnScreen()
        => RunAsync(s_groupA, async (vm, session) =>
        {
            TaskCompletionSource<IReadOnlyList<ConversationMemberItem>> late = new();
            _ = session.LoadMembersAsync(s_groupA, Arg.Any<CancellationToken>()).Returns(late.Task);
            Task reloading = vm.Room.RoomMembers.ReloadAndCountAsync();
            await vm.SelectRoomAsync(s_groupB).ConfigureAwait(true);
            Guid[] shown = [.. vm.Room.RoomMembers.Entries.Select(static e => e.MemberId)];
            string count = vm.Room.RoomMembers.CountText;

            late.SetResult([new ConversationMemberItem { MemberId = Guid.NewGuid(), DisplayName = "Cũ" }]);
            await reloading.ConfigureAwait(true);

            Assert.Equal(shown, vm.Room.RoomMembers.Entries.Select(static e => e.MemberId));
            Assert.Equal(count, vm.Room.RoomMembers.CountText);
        });

    [Fact]
    public Task Board_ReadForTheRoomBefore_DoesNotReplaceTheOneOnScreen()
        => RunAsync(s_groupA, async (vm, session) =>
        {
            TaskCompletionSource<IReadOnlyList<RoomBoardEntryItem>> late = new();
            _ = session.RoomBoard.LoadRoomBoardItemsAsync(s_groupA, Arg.Any<CancellationToken>()).Returns(late.Task);
            Task reloading = vm.Room.Board.ReloadAsync(s_groupA);
            await vm.SelectRoomAsync(s_groupB).ConfigureAwait(true);
            RoomBoardEntryViewModel shown = Assert.Single(vm.Room.Board.Items);

            late.SetResult([]);
            await reloading.ConfigureAwait(true);

            Assert.Same(shown, Assert.Single(vm.Room.Board.Items));
        });

    [Fact]
    public Task ContactCard_ForARoomThatLeftTheList_SendsNothingAndSaysSo()
        => RunAsync(s_groupA, async (vm, session) =>
        {
            await vm.MessageComposer.SendContactDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            DirectoryMemberItemViewModel card = vm.MessageComposer.SendContactDialog.Candidates.Single();
            await vm.SelectRoomAsync(s_groupB).ConfigureAwait(true);
            session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_groupA, false);

            await card.StartChatCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default, default!, default, default, default!, default, default!).ConfigureAwait(true);
            Assert.Equal(vm.L.ActionFailedNotice, vm.ActionBanner.Text);
        });

    [Fact]
    public Task BoardForm_AnotherRoomShown_DropsTheTypedItemAndStoresNothing()
        => RunAsync(s_groupA, async (vm, session) =>
        {
            vm.Room.Board.NewItemTitle = "Nháp";

            await vm.SelectRoomAsync(s_groupB).ConfigureAwait(true);
            Assert.Equal(string.Empty, vm.Room.Board.NewItemTitle);
            await vm.Room.Board.CreateCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.RoomBoard.DidNotReceiveWithAnyArgs().UpsertRoomBoardItemAsync(default, default, default, default!, default!, default, default).ConfigureAwait(true);
        });

    [Fact]
    public Task BoardRow_AnotherRoomShown_DeletesFromTheRoomItWasReadFor()
        => RunAsync(s_groupA, async (vm, session) =>
        {
            RoomBoardEntryViewModel row = Assert.Single(vm.Room.Board.Items);

            await vm.SelectRoomAsync(s_groupB).ConfigureAwait(true);
            await row.DeleteCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.RoomBoard.Received(1).DeleteRoomBoardItemAsync(s_groupA, s_item, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        });
}
