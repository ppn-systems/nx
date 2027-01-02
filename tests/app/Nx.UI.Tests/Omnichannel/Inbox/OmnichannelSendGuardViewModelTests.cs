// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Inbox;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed by the caller.")]
public sealed class OmnichannelSendGuardViewModelTests
{
    private const string ViText = "Hiện không thể gửi tin nhắn trong hội thoại này.";
    private const string EnText = "Messages can't be sent in this conversation right now.";

    [Fact]
    public async Task ActiveRoomSendUnavailable_ReplyMode_BlocksSend_AndShowsTheNeutralLine()
    {
        IWorkspaceSession session = CreateSession(sendUnavailable: true);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageComposer.ComposerText = "xin chào";

            Assert.True(vm.MessageComposer.IsSendBlocked);
            Assert.False(vm.MessageComposer.CanSendMessage);
            Assert.False(vm.MessageComposer.IsComposerInputEnabled);
            Assert.Equal(ViText, vm.MessageComposer.SendUnavailableText);

            await vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default, default!, default, default, default!, default, default!).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ActiveRoomSendUnavailable_NoteMode_AllowsTheNote()
    {
        IWorkspaceSession session = CreateSession(sendUnavailable: true);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageComposer.SetInternalNoteModeCommand.Execute(null);
            vm.MessageComposer.ComposerText = "ghi chú";

            Assert.False(vm.MessageComposer.IsSendBlocked);
            Assert.True(vm.MessageComposer.IsComposerInputEnabled);
            Assert.True(vm.MessageComposer.CanSendMessage);

            await vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.Received(1).SendMessageAsync(ChannelVmFixture.Room, Arg.Any<Guid>(), "ghi chú", Arg.Any<QuoteReplyPreview?>(), true, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ConversationChanged_ForActiveRoom_TogglesSendBlockedLive()
    {
        IWorkspaceSession session = CreateSession(sendUnavailable: false);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageComposer.ComposerText = "xin chào";
            Assert.False(vm.MessageComposer.IsSendBlocked);
            Assert.True(vm.MessageComposer.CanSendMessage);
            List<string?> changed = [];
            vm.MessageComposer.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Room(sendUnavailable: true));

            Assert.True(vm.MessageComposer.IsSendBlocked);
            Assert.False(vm.MessageComposer.CanSendMessage);
            Assert.Contains(nameof(MessageComposerViewModel.IsSendBlocked), changed);
            Assert.Contains(nameof(MessageComposerViewModel.IsComposerInputEnabled), changed);
            Assert.Contains(nameof(MessageComposerViewModel.CanSendMessage), changed);

            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Room(sendUnavailable: false));

            Assert.False(vm.MessageComposer.IsSendBlocked);
            Assert.True(vm.MessageComposer.CanSendMessage);
        }
    }

    [Fact]
    public void SendUnavailableText_ContainsNoStateOrReason()
    {
        IWorkspaceSession session = CreateSession(sendUnavailable: true);
        WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), TimeProvider.System);
        string[] forbidden = ["relogin", "NeedsRelogin", "session", "đăng nhập", "Zalo"];
        foreach (AppLocale locale in new[] { AppLocale.Vietnamese, AppLocale.English })
        {
            LocalizationService loc = new() { Locale = locale };
            string text = loc.Get("OmnichannelSendUnavailableText");
            Assert.Equal(locale == AppLocale.Vietnamese ? ViText : EnText, text);
            foreach (string word in forbidden)
            {
                Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase);
            }
        }

        Assert.Equal(ViText, vm.MessageComposer.SendUnavailableText);
    }

    [Fact]
    public async Task ChannelAccountNotice_OneAndMany_UseTheTwoFormats()
    {
        IWorkspaceSession session = CreateSession(sendUnavailable: false);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            IReadOnlyList<ChannelAccountNoticeItem> one = new List<ChannelAccountNoticeItem> { new("Shop A") };
            session.ChannelAccounts.ChannelAccountNoticesChanged += Raise.Event<Action<IReadOnlyList<ChannelAccountNoticeItem>>>(one);

            Assert.True(vm.CustomerInfo.HasChannelAccountNotice);
            Assert.Equal("Tài khoản kênh “Shop A” cần được kết nối lại. Hãy kết nối lại trên trang quản trị.", vm.CustomerInfo.ChannelAccountNoticeText);

            IReadOnlyList<ChannelAccountNoticeItem> many = new List<ChannelAccountNoticeItem> { new("A"), new("B") };
            session.ChannelAccounts.ChannelAccountNoticesChanged += Raise.Event<Action<IReadOnlyList<ChannelAccountNoticeItem>>>(many);

            Assert.Equal("2 tài khoản kênh cần được kết nối lại. Hãy kết nối lại trên trang quản trị.", vm.CustomerInfo.ChannelAccountNoticeText);
        }
    }

    [Fact]
    public async Task ChannelAccountNotice_None_IsHidden()
    {
        IWorkspaceSession session = CreateSession(sendUnavailable: false);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(vm.CustomerInfo.HasChannelAccountNotice);
            Assert.Equal(string.Empty, vm.CustomerInfo.ChannelAccountNoticeText);
        }
    }

    [Fact]
    public async Task InternalChatRoom_IsNeverSendBlocked()
    {
        IWorkspaceSession session = CreateSession(sendUnavailable: true);
        ConversationRoomItem chat = new()
        {
            RoomId = Guid.Parse("01930000-0000-7000-8000-00000000e401"),
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "General",
            IsExternalSendUnavailable = true,
        };
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([Room(true), chat]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([Room(true), chat]));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.SelectRoomAsync(chat.RoomId).ConfigureAwait(true);
            vm.MessageComposer.ComposerText = "hi";

            Assert.False(vm.Room.IsOmnichannelRoom);
            Assert.False(vm.MessageComposer.IsSendBlocked);
            Assert.True(vm.MessageComposer.CanSendMessage);
        }
    }

    private static ConversationRoomItem Room(bool sendUnavailable)
        => new()
        {
            RoomId = ChannelVmFixture.Room,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
            Title = "Lan",
            ChannelContactId = ChannelVmFixture.Contact,
            ChannelAccountId = Guid.Parse("01930000-0000-7000-8000-00000000e501"),
            IsExternalSendUnavailable = sendUnavailable,
            LastSeq = 1,
            LastActivityAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero),
        };

    private static IWorkspaceSession CreateSession(bool sendUnavailable)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Create(
            new HashSet<string> { "omnichannel.conversation.read", "omnichannel.conversation.handle", "omnichannel.note.write" }));
        ConversationRoomItem room = Room(sendUnavailable);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.ChannelAccounts.LoadChannelAccountNoticesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChannelAccountNoticeItem>>([]));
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
}
