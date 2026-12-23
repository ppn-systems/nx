// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Socket.Chat;
using Nx.Shell.Services.Session;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.Composer;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>What a member sees when an administrator closes a room or changes who is in it.</summary>
public sealed class ClosedRoomTests
{
    [Fact]
    public async Task Composer_GoesWhenTheRoomIsClosed_EvenForAnOwner_AndComesBack()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            MessageComposerViewModel composer = scene.Vm.MessageComposer;
            composer.ComposerText = "bài tập";
            ConversationRoomItem open = PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: true, RoomMemberRole.Owner);

            scene.Push(open with { IsClosed = true });

            Assert.False(composer.IsComposerVisible);
            Assert.False(composer.CanSendMessage);
            Assert.Contains("đã đóng", composer.PostingRestrictedText, StringComparison.Ordinal);
            Assert.Equal("bài tập", composer.ComposerText);

            scene.Push(open);

            Assert.True(composer.IsComposerVisible);
            Assert.True(composer.CanSendMessage);
            Assert.Empty(composer.PostingRestrictedText);
        }
    }

    [Fact]
    public async Task RestrictedLine_SaysTheRoomWasClosed_WhenAlreadyRestricted()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync(maySend: false).ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            MessageComposerViewModel composer = scene.Vm.MessageComposer;
            List<string?> changed = [];
            composer.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false) with { IsClosed = true });

            Assert.Contains(nameof(MessageComposerViewModel.PostingRestrictedText), changed);
            Assert.Contains("đã đóng", composer.PostingRestrictedText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task RoomEvent_ReadsTheMembersOfTheOpenRoomAgain()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            scene.Session.ClearReceivedCalls();

            scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = PostingRestrictionScene.RoomId,
                RoomSeq = 2,
                SenderId = Guid.CreateVersion7(),
                SenderName = "Admin",
                IsSystem = true,
                Body = "Quản trị viên của trường đã thêm thành viên vào nhóm.",
                CreatedAtUtc = DateTimeOffset.UnixEpoch,
            });

            _ = scene.Session.Received(1).LoadMembersAsync(PostingRestrictionScene.RoomId, Arg.Any<CancellationToken>());
        }
    }

    [Theory]
    [InlineData(RoomSystemEventCodes.AdministratorAppointedOwner, "trưởng nhóm mới")]
    [InlineData(RoomSystemEventCodes.AdministratorRemovedOwner, "thôi vai trò trưởng nhóm")]
    [InlineData(RoomSystemEventCodes.AdministratorAddedMembers, "thêm thành viên")]
    [InlineData(RoomSystemEventCodes.AdministratorRemovedMember, "ra khỏi nhóm")]
    [InlineData(RoomSystemEventCodes.AdministratorClosedRoom, "đã đóng nhóm")]
    [InlineData(RoomSystemEventCodes.AdministratorReopenedRoom, "mở lại nhóm")]
    [InlineData("admin.something_new", "đã được cập nhật")]
    public void SystemMessage_IsShownInWords_NeverAsItsCode(string code, string expected)
    {
        ChatMessageSnapshot snapshot = new(
            Guid.CreateVersion7(), Guid.CreateVersion7(), 1, 1, Guid.CreateVersion7(), Guid.CreateVersion7(),
            MessageKind.System, Guid.Empty, code, [], false, 1_790_000_000_000, 0, false);

        ChatMessageItem item = WorkspaceModelMapper.MapMessage(snapshot, Guid.CreateVersion7(), "Tôi", new LocalizationService());

        Assert.True(item.IsSystem);
        Assert.Contains(expected, item.Body, StringComparison.Ordinal);
    }
}
