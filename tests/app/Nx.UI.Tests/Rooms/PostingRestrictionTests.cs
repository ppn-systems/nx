// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Omnichannel;
using NSubstitute;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>A member who may not post in a room is offered nothing that would send there.</summary>
public sealed class PostingRestrictionTests
{
    [Theory]
    [InlineData(ConversationKind.Direct, RoomMemberRole.Member, false, true)]
    [InlineData(ConversationKind.Direct, RoomMemberRole.Member, true, true)]
    [InlineData(ConversationKind.Direct, RoomMemberRole.Moderator, false, true)]
    [InlineData(ConversationKind.Direct, RoomMemberRole.Owner, false, true)]
    [InlineData(ConversationKind.PublicChannel, RoomMemberRole.Member, false, false)]
    [InlineData(ConversationKind.PublicChannel, RoomMemberRole.Member, true, true)]
    [InlineData(ConversationKind.PublicChannel, RoomMemberRole.Moderator, false, true)]
    [InlineData(ConversationKind.PublicChannel, RoomMemberRole.Owner, false, true)]
    [InlineData(ConversationKind.PrivateChannel, RoomMemberRole.Member, false, false)]
    [InlineData(ConversationKind.PrivateChannel, RoomMemberRole.Member, true, true)]
    [InlineData(ConversationKind.PrivateChannel, RoomMemberRole.Moderator, false, true)]
    [InlineData(ConversationKind.PrivateChannel, RoomMemberRole.Owner, false, true)]
    public void Rule_ByKindRoleAndSwitch(ConversationKind kind, RoomMemberRole role, bool sendSwitch, bool expected)
    {
        RoomMemberPermissions permissions = sendSwitch
            ? RoomMemberPermissions.SendMessages
            : RoomMemberPermissions.All & ~RoomMemberPermissions.SendMessages;

        Assert.Equal(expected, RoomPostingRule.MayPost(kind, role, permissions));
    }

    [Fact]
    public void Rule_LeavesCustomerConversationsAlone()
    {
        ConversationRoomItem room = PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false) with
        {
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
        };

        Assert.True(RoomPostingRule.MayPost(room));
    }

    [Fact]
    public async Task Composer_GoesAndComesBackWithALiveChange_AndKeepsTheDraft()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            MessageComposerViewModel composer = scene.Vm.MessageComposer;
            composer.ComposerText = "bài tập";

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));

            Assert.False(composer.IsComposerVisible);
            Assert.True(composer.IsPostingRestricted);
            Assert.False(composer.CanSendMessage);
            Assert.Equal("bài tập", composer.ComposerText);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: true));

            Assert.True(composer.IsComposerVisible);
            Assert.False(composer.IsPostingRestricted);
            Assert.True(composer.CanSendMessage);
            Assert.Equal("bài tập", composer.ComposerText);
        }
    }

    [Theory]
    [InlineData(RoomMemberRole.Moderator)]
    [InlineData(RoomMemberRole.Owner)]
    public async Task Composer_FollowsALiveRoleChange(RoomMemberRole promotedTo)
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync(maySend: false).ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            Assert.False(scene.Vm.MessageComposer.IsComposerVisible);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false, promotedTo));
            Assert.True(scene.Vm.MessageComposer.IsComposerVisible);
            Assert.NotNull(scene.Row().EditMessageCommand);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));
            Assert.False(scene.Vm.MessageComposer.IsComposerVisible);
            Assert.Null(scene.Row().EditMessageCommand);
        }
    }

    [Fact]
    public async Task Draft_SurvivesLeavingAndReopeningARestrictedRoom()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            scene.Vm.MessageComposer.ComposerText = "bài tập";
            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));

            await scene.Vm.SelectRoomAsync(PostingRestrictionScene.OtherRoomId).ConfigureAwait(true);
            Assert.True(scene.Vm.MessageComposer.IsComposerVisible);
            Assert.Equal(string.Empty, scene.Vm.MessageComposer.ComposerText);

            await scene.Vm.SelectRoomAsync(PostingRestrictionScene.RoomId).ConfigureAwait(true);
            Assert.False(scene.Vm.MessageComposer.IsComposerVisible);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: true));
            Assert.Equal("bài tập", scene.Vm.MessageComposer.ComposerText);
        }
    }

    [Fact]
    public async Task EditIsNotOffered_AndRecallStays()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            Assert.NotNull(scene.Row().EditMessageCommand);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));

            Assert.Null(scene.Row().EditMessageCommand);
            Assert.NotNull(scene.Row().RecallMessageCommand);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: true));
            Assert.NotNull(scene.Row().EditMessageCommand);
        }
    }

    [Fact]
    public async Task OpenReply_Ends_AndTheTypedTextStays()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            MessageComposerViewModel composer = scene.Vm.MessageComposer;
            composer.ComposerText = "em nộp rồi";
            scene.Row().ReplyCommand.Execute(null);
            Assert.True(composer.HasActiveQuoteReply);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));

            Assert.False(composer.HasActiveQuoteReply);
            Assert.Equal("em nộp rồi", composer.ComposerText);

            scene.Row().ReplyCommand.Execute(null);
            Assert.False(composer.HasActiveQuoteReply);
        }
    }

    [Fact]
    public async Task ReplyIsNotOffered_AndComesBack()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            Assert.True(scene.Row().CanReply);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));
            Assert.False(scene.Row().CanReply);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: true));
            Assert.True(scene.Row().CanReply);
        }
    }

    [Fact]
    public async Task OpenEdit_Ends_AndTheTypedTextStartsTheNextEdit()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            MessageActionsViewModel actions = scene.Vm.MessageTimeline.MessageActions;
            scene.Row().EditMessageCommand!.Execute(null);
            actions.EditDraft = "Chào cả lớp 12A1";

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));
            Assert.False(actions.IsEditOpen);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: true));
            Assert.False(actions.IsEditOpen);
            scene.Row().EditMessageCommand!.Execute(null);
            Assert.Equal("Chào cả lớp 12A1", actions.EditDraft);

            // Once taken back it is an ordinary edit again: a cancelled one starts from the message.
            actions.CancelCommand.Execute(null);
            scene.Row().EditMessageCommand!.Execute(null);
            Assert.Equal("Chào cả lớp", actions.EditDraft);
        }
    }

    [Fact]
    public async Task EmojiPick_LeavesTheHiddenDraftAlone()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            MessageComposerViewModel composer = scene.Vm.MessageComposer;
            composer.ComposerText = "a";
            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));

            composer.StickerEmojiPicker.InsertEmojiCommand.Execute("X");

            Assert.Equal("a", composer.ComposerText);
        }
    }

    [Fact]
    public async Task Line_HasTextOnlyWhileTheRestrictionLasts()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            MessageComposerViewModel composer = scene.Vm.MessageComposer;
            List<string> told = [];
            composer.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MessageComposerViewModel.PostingRestrictedText))
                {
                    told.Add(composer.PostingRestrictedText);
                }
            };
            Assert.Equal(string.Empty, composer.PostingRestrictedText);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));
            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: true));

            Assert.Equal(["Chỉ quản trị viên của nhóm mới gửi được tin nhắn.", string.Empty], told);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpenEdit_EndsWhenItsRoomLostTheRightBehindAnother(bool otherRoomMaySend)
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            MessageActionsViewModel actions = scene.Vm.MessageTimeline.MessageActions;
            scene.Row().EditMessageCommand!.Execute(null);
            actions.EditDraft = "đã sửa";
            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.OtherRoomId, otherRoomMaySend));

            await scene.Vm.SelectRoomAsync(PostingRestrictionScene.OtherRoomId).ConfigureAwait(true);
            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));
            await scene.Vm.SelectRoomAsync(PostingRestrictionScene.RoomId).ConfigureAwait(true);

            Assert.False(actions.IsEditOpen);
            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: true));
            scene.Row().EditMessageCommand!.Execute(null);
            Assert.Equal("đã sửa", actions.EditDraft);
        }
    }

    [Fact]
    public async Task OpenEdit_StaysWhenAnotherRoomLosesTheRight()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            MessageActionsViewModel actions = scene.Vm.MessageTimeline.MessageActions;
            scene.Row().EditMessageCommand!.Execute(null);
            actions.EditDraft = "đã sửa";

            await scene.Vm.SelectRoomAsync(PostingRestrictionScene.OtherRoomId).ConfigureAwait(true);
            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.OtherRoomId, maySend: false));
            Assert.False(scene.Vm.MessageComposer.IsComposerVisible);
            Assert.True(actions.IsEditOpen);

            await scene.Vm.SelectRoomAsync(PostingRestrictionScene.RoomId).ConfigureAwait(true);
            Assert.True(actions.IsEditOpen);
            Assert.Equal("đã sửa", actions.EditDraft);
        }
    }

    [Fact]
    public async Task Share_LeavesTheRoomOut()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            scene.Row().ShareCommand!.Execute(null);
            Assert.Equal(
                [PostingRestrictionScene.RoomId, PostingRestrictionScene.OtherRoomId],
                scene.Vm.MessageTimeline.ShareModal.FilteredTargets.Select(static t => t.RoomId).Order());

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));
            scene.Row().ShareCommand!.Execute(null);

            Assert.Equal(
                [PostingRestrictionScene.OtherRoomId],
                scene.Vm.MessageTimeline.ShareModal.FilteredTargets.Select(static t => t.RoomId));
        }
    }

    [Fact]
    public async Task Typing_IsStoppedAndNotSentAgain()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            scene.Vm.MessageComposer.ComposerText = "a";
            Assert.Equal([(PostingRestrictionScene.RoomId, true)], scene.Presence.Sent);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));
            Assert.Equal([(PostingRestrictionScene.RoomId, true), (PostingRestrictionScene.RoomId, false)], scene.Presence.Sent);

            scene.Vm.MessageComposer.ComposerText = "ab";
            scene.Vm.Room.Presence.SendTyping(PostingRestrictionScene.RoomId, true);

            Assert.Equal([(PostingRestrictionScene.RoomId, true), (PostingRestrictionScene.RoomId, false)], scene.Presence.Sent);
        }
    }

    [Fact]
    public async Task Paste_DoesNothing()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync(maySend: false).ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            Assert.False(await scene.Vm.MessageComposer.Attachments.TryPasteMediaFromClipboardAsync().ConfigureAwait(true));
            Assert.Equal(0, scene.ClipboardReads);
            Assert.False(scene.Vm.MessageComposer.Attachments.HasPendingAttachment);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: true));
            Assert.True(await scene.Vm.MessageComposer.Attachments.TryPasteMediaFromClipboardAsync().ConfigureAwait(true));
            Assert.Equal(1, scene.ClipboardReads);
        }
    }

    [Fact]
    public async Task OpenToolDialogs_Close_AndStayClosed()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            MessageComposerViewModel composer = scene.Vm.MessageComposer;
            composer.OpenCreatePollCommand.Execute(null);
            await composer.SendContactModal.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(composer.PollModal.IsOpen);
            Assert.True(composer.SendContactModal.IsOpen);
            composer.QuickBoardModal.OpenNoteCommand.Execute(null);
            Assert.True(composer.QuickBoardModal.IsOpen);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));

            Assert.False(composer.PollModal.IsOpen);
            Assert.False(composer.SendContactModal.IsOpen);
            Assert.False(composer.QuickBoardModal.IsOpen);
            composer.OpenCreatePollCommand.Execute(null);
            Assert.False(composer.PollModal.IsOpen);
        }
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task Sticker_IsSentOnlyWhereTheMemberMayPost(bool maySend, int sends)
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync(maySend).ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            scene.Vm.MessageComposer.StickerEmojiPicker.FilteredStickers[0].SelectCommand.Execute(null);

            Assert.Equal(sends, scene.Session.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(IWorkspaceSession.SendMessageAsync)));
        }
    }
}
