// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Workspace.Notifications;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Rooms.RoomSettings;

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

            // The read comes after a short wait, so that a burst of events makes one.
            scene.Time.Advance(TimeSpan.FromSeconds(2));
            for (int i = 0; i < 3000 && !scene.Session.ReceivedCalls().Any(static c => c.GetMethodInfo().Name == nameof(IWorkspaceSession.LoadMembersAsync)); i++)
            {
                await Task.Delay(10).ConfigureAwait(true);
            }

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

    [Fact]
    public async Task PushedRoomEvent_IsNoUnreadNotificationPreviewOrMoveUp()
    {
        ConversationRoomItem open = NotifyLevelWorkspaceHarness.Room(NotifyLevelWorkspaceHarness.ActiveRoom, ConversationKind.PrivateChannel, NotifyLevel.All);
        ConversationRoomItem other = NotifyLevelWorkspaceHarness.Room(NotifyLevelWorkspaceHarness.OtherRoom, ConversationKind.PrivateChannel, NotifyLevel.All, unread: 2) with
        {
            LastMessagePreview = "bài tập",
            LastActivityAtUtc = NotifyLevelWorkspaceHarness.Now.AddHours(-1),
        };
        NotifyLevelWorkspaceHarness harness = new([open, other]);
        await using (harness.Vm.ConfigureAwait(true))
        {
            await harness.Vm.InitializeAsync().ConfigureAwait(true);
            await harness.Vm.SelectRoomAsync(open.RoomId).ConfigureAwait(true);

            harness.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(Event(other.RoomId, 2));

            Assert.Equal([open.RoomId, other.RoomId], harness.Vm.ConversationList.Conversations.Select(static r => r.RoomId));
            ConversationListItemViewModel row = harness.Vm.ConversationList.Conversations[1];
            Assert.Equal(2, row.UnreadCount);
            Assert.Contains("bài tập", row.PreviewText, StringComparison.Ordinal);
            Assert.Empty(harness.Candidates);
        }
    }

    [Fact]
    public async Task ClosedRoom_TurnsOffItsSettings_ForAnOwnerToo()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        await using (scene.Vm.ConfigureAwait(true))
        {
            ConversationRoomItem open = PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: true, RoomMemberRole.Owner);
            scene.Push(open);
            scene.Vm.Room.CanManageActiveRoom = true;

            scene.Push(open with { IsClosed = true });

            Assert.False(scene.Vm.Room.CanChangeRoomSettings);
            Assert.False(scene.Vm.Room.CanEditActiveRoomInfo);
            Assert.False(scene.Vm.Room.RoomActions.SharingBlocked.CanToggle);
        }
    }

    private static ChatMessageItem Event(Guid roomId, long seq) => new()
    {
        MessageId = Guid.CreateVersion7(),
        RoomId = roomId,
        RoomSeq = seq,
        ModSeq = seq,
        SenderId = Guid.CreateVersion7(),
        SenderName = "Admin",
        IsSystem = true,
        Body = "Quản trị viên của trường đã đóng nhóm.",
        CreatedAtUtc = DateTimeOffset.UnixEpoch.AddDays(1),
    };
}
