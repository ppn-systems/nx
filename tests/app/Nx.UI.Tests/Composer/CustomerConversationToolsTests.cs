// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>A customer conversation offers no internal-chat tool and receives no colleague's contact card.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed via await using.")]
public sealed class CustomerConversationToolsTests
{
    private static readonly Guid s_group = Guid.Parse("01930000-0000-7000-8000-00000000fb01");
    private static readonly Guid s_colleague = Guid.Parse("01930000-0000-7000-8000-00000000fb02");

    private static IWorkspaceSession CreateSession(bool sendUnavailable = false, DateTimeOffset? replyDeadline = null)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Create(new HashSet<string>
        {
            "omnichannel.conversation.read",
            "omnichannel.conversation.handle",
            "omnichannel.note.write",
        }));
        IReadOnlyList<ConversationRoomItem> rooms =
        [
            new ConversationRoomItem
            {
                RoomId = ChannelVmFixture.Room,
                Section = WorkspaceSection.Omnichannel,
                Kind = ConversationKind.ExternalCustomer,
                ExternalChannel = ChannelKind.ZaloPersonal,
                Title = "Lan",
                ChannelContactId = ChannelVmFixture.Contact,
                IsExternalSendUnavailable = sendUnavailable,
                ReplyDeadlineUtc = replyDeadline,
                LastSeq = 1,
                LastActivityAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero),
            },
            new ConversationRoomItem
            {
                RoomId = s_group,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PrivateChannel,
                Title = "Nhóm A",
                MyRole = RoomMemberRole.Owner,
                MemberPermissions = RoomMemberPermissions.All,
                LastSeq = 1,
                LastActivityAtUtc = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero),
            },
        ];
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.ChannelAccounts.LoadChannelAccountNoticesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChannelAccountNoticeItem>>([]));
        _ = session.RoomBoard.LoadRoomBoardItemsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<RoomBoardEntryItem>>([]));
        DirectoryStub.Answers(session, [new ConversationMemberItem { MemberId = s_colleague, DisplayName = "Anna", Email = "anna@truong.example" }]);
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

    [Fact]
    public async Task TheCreatePollTool_InAGroupOfAPlatform_OpensItsForm_AndSendsOnePollOnOnePress()
    {
        IWorkspaceSession session = CreateSession();
        _ = session.ChannelPolls.CanActOnChannelPolls.Returns(true);
        _ = session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle, OmnichannelPermissions.Assign));
        IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync(CancellationToken.None).ConfigureAwait(true);
        rooms = [rooms[0] with { IsGroup = true }, rooms[1]];
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.ChannelPolls.CreateChannelPollAsync(default, default!, default).ReturnsForAnyArgs(Task.FromResult(ChannelPollActResult.Done));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            MessageComposerViewModel composer = vm.MessageComposer;
            Assert.True(composer.OffersPollTool);

            composer.OpenCreatePollCommand.Execute(null);
            Assert.True(composer.PollDialog.IsOpen);
            Assert.True(composer.PollDialog.IsChannel);
            composer.PollDialog.Question = "Ăn gì?";
            composer.PollDialog.Options[0].Text = "Phở";
            composer.PollDialog.Options[1].Text = "Bún";
            await composer.PollDialog.ConfirmCreateCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.ChannelPolls.Received(1)
                .CreateChannelPollAsync(ChannelVmFixture.Room, Arg.Is<NewChannelPoll>(static p => p.Question == "Ăn gì?" && p.Options.Count == 2), Arg.Any<CancellationToken>())
                .ConfigureAwait(true);
        }
    }

    private static async Task OpenAllAsync(MessageComposerViewModel composer)
    {
        composer.OpenCreatePollCommand.Execute(null);
        composer.QuickBoardDialog.OpenReminderCommand.Execute(null);
        composer.QuickBoardDialog.OpenNoteCommand.Execute(null);
        await composer.SendContactDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    [Fact]
    public async Task OpenCommands_InACustomerConversation_OpenOnlyTheContactCardOfAnInternalNote()
    {
        IWorkspaceSession session = CreateSession();
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            MessageComposerViewModel composer = vm.MessageComposer;

            await OpenAllAsync(composer).ConfigureAwait(true);

            Assert.False(composer.PollDialog.IsOpen);
            Assert.False(composer.QuickBoardDialog.IsOpen);
            Assert.False(composer.SendContactDialog.IsOpen);
            _ = await session.MemberDirectory.DidNotReceiveWithAnyArgs().SearchOrganizationMembersAsync(default!, default, default).ConfigureAwait(true);

            composer.SetInternalNoteModeCommand.Execute(null);
            await OpenAllAsync(composer).ConfigureAwait(true);

            Assert.False(composer.PollDialog.IsOpen);
            Assert.False(composer.QuickBoardDialog.IsOpen);
            Assert.True(composer.SendContactDialog.IsOpen);
            await composer.SendContactDialog.Candidates.Single().StartChatCommand.ExecuteAsync(null).ConfigureAwait(true);

            object?[] sent = Assert.Single(
                session.ReceivedCalls(),
                static c => c.GetMethodInfo().Name == nameof(IWorkspaceSession.SendMessageAsync)).GetArguments();
            Assert.Equal(ChannelVmFixture.Room, sent[0]);
            Assert.Equal(true, sent[4]);
        }
    }

    [Fact]
    public async Task OpenCommands_InAnInternalRoom_OpenAllFour()
    {
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(CreateSession(), new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.SelectRoomAsync(s_group).ConfigureAwait(true);
            MessageComposerViewModel composer = vm.MessageComposer;

            composer.OpenCreatePollCommand.Execute(null);
            Assert.True(composer.PollDialog.IsOpen);
            composer.QuickBoardDialog.OpenReminderCommand.Execute(null);
            Assert.True(composer.QuickBoardDialog.IsOpen);
            composer.QuickBoardDialog.CloseCommand.Execute(null);
            composer.QuickBoardDialog.OpenNoteCommand.Execute(null);
            Assert.True(composer.QuickBoardDialog.IsOpen);
            await composer.SendContactDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(composer.SendContactDialog.IsOpen);
        }
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    public async Task Sticker_AsAPublicReply_IsSentOnlyWhereTheCustomerCanBeReached(bool sendUnavailable, bool windowClosed, int sends)
    {
        DateTimeOffset deadline = new(2026, 12, windowClosed ? 18 : 19, 13, 0, 0, TimeSpan.Zero);
        IWorkspaceSession session = CreateSession(sendUnavailable, deadline);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageComposer.StickerEmojiPicker.FilteredStickers[0].SelectCommand.Execute(null);

            Assert.Equal(sends, session.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(IWorkspaceSession.SendMessageAsync)));
        }
    }

    [Fact]
    public async Task BoardForm_InACustomerConversation_StoresNothing()
    {
        IWorkspaceSession session = CreateSession();
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.Room.Board.NewItemTitle = "Nhắc";

            await vm.Room.Board.CreateCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.RoomBoard.DidNotReceiveWithAnyArgs().UpsertRoomBoardItemAsync(default, default, default, default!, default!, default, default).ConfigureAwait(true);
        }
    }
}
