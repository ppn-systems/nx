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
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Inbox;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; the view model disposes its session.")]
public sealed class ReplyWindowTests
{
    private const string ClosedText = "Đã quá thời hạn trả lời khách hàng; bạn vẫn ghi chú nội bộ được và có thể trả lời khi khách nhắn lại.";

    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task DeadlinePassingWithTheRoomOpen_BlocksTheReply_KeepsTheDraft_AndACustomerMessageUnblocks()
    {
        FakeTimeProvider time = new(s_now);
        IWorkspaceSession session = CreateSession(Room(s_now.AddMinutes(61)));
        WorkspaceViewModel vm = await OpenAsync(session, time).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageComposer.ComposerText = "chào anh";
            Assert.True(vm.MessageComposer.CanSendMessage);
            Assert.Equal("Còn 1 giờ 1 phút để trả lời khách hàng", vm.CustomerInfo.ReplyWindow.TimeLeftText);
            List<string?> changed = [];
            vm.MessageComposer.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            time.Advance(TimeSpan.FromMinutes(2));

            Assert.Equal("Còn 59 phút để trả lời khách hàng", vm.CustomerInfo.ReplyWindow.TimeLeftText);
            Assert.True(vm.MessageComposer.CanSendMessage);

            time.Advance(TimeSpan.FromMinutes(59));

            Assert.Contains(nameof(vm.MessageComposer.IsSendBlocked), changed);
            Assert.True(vm.MessageComposer.IsSendBlocked);
            Assert.False(vm.MessageComposer.CanSendMessage);
            Assert.False(vm.MessageComposer.CanSubmitComposer);
            Assert.True(vm.MessageComposer.IsComposerInputEnabled);
            Assert.Equal(ClosedText, vm.MessageComposer.SendUnavailableText);
            Assert.False(vm.CustomerInfo.ReplyWindow.HasTimeLeft);
            Assert.Equal("chào anh", vm.MessageComposer.ComposerText);
            await vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
            _ = await session.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default, default!, default, default, default!, default, default!).ConfigureAwait(true);

            vm.MessageComposer.SetInternalNoteModeCommand.Execute(null);
            Assert.False(vm.MessageComposer.IsSendBlocked);
            Assert.True(vm.MessageComposer.CanSendMessage);
            vm.MessageComposer.SetPublicReplyModeCommand.Execute(null);

            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Room(time.GetUtcNow().AddHours(24)));

            Assert.False(vm.MessageComposer.IsSendBlocked);
            Assert.True(vm.MessageComposer.CanSendMessage);
            Assert.Equal("Còn 24 giờ 0 phút để trả lời khách hàng", vm.CustomerInfo.ReplyWindow.TimeLeftText);
        }
    }

    [Fact]
    public async Task ServerRefusal_WhileThisDeviceStillCountsTimeLeft_BlocksTheReply_AndReturnsTheDraft()
    {
        // This device's clock is far behind: by its count the window is open for hours.
        FakeTimeProvider time = new(s_now);
        ConversationRoomItem room = Room(s_now.AddHours(5));
        IWorkspaceSession session = CreateSession(room);
        _ = session.SendMessageAsync(default, default, default!, default, default, default!, default, default!).ReturnsForAnyArgs(call =>
        {
            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(room with { IsReplyRefusedAsLate = true });
            return Task.FromResult(Refused(call.ArgAt<Guid>(0), call.ArgAt<Guid>(1), call.ArgAt<string>(2)));
        });
        // Posted work waits, as on a real UI thread where the send continues before the room's update runs.
        HeldDispatcher dispatcher = new();
        WorkspaceViewModel vm = await OpenAsync(session, time, dispatcher).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageComposer.ComposerText = "chào anh";
            dispatcher.Hold = true;
            int entries = vm.MessageTimeline.TimelineEntries.Count;

            await vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal("chào anh", vm.MessageComposer.ComposerText);
            dispatcher.Release();

            Assert.Equal(entries, vm.MessageTimeline.TimelineEntries.Count);
            Assert.True(vm.MessageComposer.IsSendBlocked);
            Assert.False(vm.MessageComposer.CanSendMessage);
            Assert.Equal(ClosedText, vm.MessageComposer.SendUnavailableText);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RefusalAfterLeavingTheRoom_KeepsTheText_AsDraftOrFailedMessage(bool restoreDrafts)
    {
        FakeTimeProvider time = new(s_now);
        ConversationRoomItem room = Room(s_now.AddHours(5));
        ConversationRoomItem other = room with { RoomId = Guid.CreateVersion7(), Title = "Mai" };
        IWorkspaceSession session = CreateSession(room, other);
        TaskCompletionSource<ChatMessageItem> reply = new();
        Guid clientMessageId = Guid.Empty;
        _ = session.SendMessageAsync(default, default, default!, default, default, default!, default, default!).ReturnsForAnyArgs(call =>
        {
            clientMessageId = call.ArgAt<Guid>(1);
            return reply.Task;
        });
        WorkspaceViewModel vm = await OpenAsync(session, time).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.ApplyPreferences(new UserPreferences { AutoRestoreDrafts = restoreDrafts });
            vm.MessageComposer.ComposerText = "chào anh";
            Task send = vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);
            await vm.SelectRoomAsync(other.RoomId).ConfigureAwait(true);
            session.ClearReceivedCalls();
            session.Attachments.ClearReceivedCalls();

            reply.SetResult(Refused(room.RoomId, clientMessageId, "chào anh"));
            await send.ConfigureAwait(true);
            await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);

            Assert.Equal(restoreDrafts ? "chào anh" : string.Empty, vm.MessageComposer.ComposerText);
            Assert.Equal(!restoreDrafts, vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Any(static m => m.Message.Body == "chào anh"));
            if (!restoreDrafts)
            {
                await session.DidNotReceive().SaveDraftAsync(room.RoomId, Arg.Is<RoomDraftState?>(d => d != null), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            }
        }
    }

    [Fact]
    public async Task LateRefusal_InTheOpenRoom_PutsTextAndFileBack()
    {
        ConversationRoomItem room = Room(s_now.AddHours(5));
        IWorkspaceSession session = CreateSession(room);
        _ = session.Attachments.SendAttachmentMessageAsync(default, default, default!, default!, default, default!, default).ReturnsForAnyArgs(call =>
            Task.FromResult(Refused(room.RoomId, call.ArgAt<Guid>(1), "gửi anh")));
        WorkspaceViewModel vm = await OpenAsync(session, new FakeTimeProvider(s_now), picker: PickerWithImage()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);
            vm.MessageComposer.ComposerText = "gửi anh";

            await vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.Attachments.ReceivedWithAnyArgs(1).SendAttachmentMessageAsync(default, default, default!, default!, default, default!, default).ConfigureAwait(true);
            Assert.Equal("gửi anh", vm.MessageComposer.ComposerText);
            Assert.Equal("báo giá.png", Assert.Single(vm.MessageComposer.Attachments.PendingAttachments).FileName);
        }
    }

    [Fact]
    public async Task LateRefusal_InTheOpenRoom_PutsTextAndQuoteBack()
    {
        ConversationRoomItem room = Room(s_now.AddHours(5));
        IWorkspaceSession session = CreateSession(room);
        _ = session.SendMessageAsync(default, default, default!, default, default, default!, default, default!).ReturnsForAnyArgs(call =>
            Task.FromResult(Refused(room.RoomId, call.ArgAt<Guid>(1), "chào anh")));
        QuoteReplyPreview quote = new(Guid.CreateVersion7(), "Lan", "báo giá?");
        WorkspaceViewModel vm = await OpenAsync(session, new FakeTimeProvider(s_now)).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageComposer.ComposerText = "chào anh";
            vm.MessageComposer.ActiveQuoteReply = quote;

            await vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal("chào anh", vm.MessageComposer.ComposerText);
            Assert.Equal(quote, vm.MessageComposer.ActiveQuoteReply);
            Assert.DoesNotContain(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>(), static m => m.Message.Body == "chào anh");
        }
    }

    [Fact]
    public async Task LateRefusal_OfAFullTray_PutsEveryFileBack()
    {
        ConversationRoomItem room = Room(s_now.AddHours(5));
        IWorkspaceSession session = CreateSession(room);
        _ = session.Attachments.SendAttachmentMessageAsync(default, default, default!, default!, default, default!, default).ReturnsForAnyArgs(call =>
            Task.FromResult(Refused(room.RoomId, call.ArgAt<Guid>(1), string.Empty)));
        FakeFilePickerService picker = new();
        string[] names = [.. Enumerable.Range(1, AttachmentBatch.MaxFiles).Select(static i => $"{i}.png")];
        picker.NextImages.AddRange(names.Select(static name => new PickedMediaFile { FileName = name, ContentType = "image/png", Data = new byte[16], ImageWidth = 10, ImageHeight = 10 }));
        WorkspaceViewModel vm = await OpenAsync(session, new FakeTimeProvider(s_now), picker: picker).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);

            await vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(names, vm.MessageComposer.Attachments.PendingAttachments.Select(static a => a.FileName));
        }
    }

    [Fact]
    public async Task LateRefusal_AfterLeavingTheRoom_KeepsTextAndQuoteInThatRoomsDraft()
    {
        ConversationRoomItem room = Room(s_now.AddHours(5));
        ConversationRoomItem other = room with { RoomId = Guid.CreateVersion7(), Title = "Mai" };
        IWorkspaceSession session = CreateSession(room, other);
        TaskCompletionSource<ChatMessageItem> reply = new();
        Guid clientMessageId = Guid.Empty;
        _ = session.SendMessageAsync(default, default, default!, default, default, default!, default, default!).ReturnsForAnyArgs(call =>
        {
            clientMessageId = call.ArgAt<Guid>(1);
            return reply.Task;
        });
        QuoteReplyPreview quote = new(Guid.CreateVersion7(), "Lan", "báo giá?");
        WorkspaceViewModel vm = await OpenAsync(session, new FakeTimeProvider(s_now)).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageComposer.ComposerText = "chào anh";
            vm.MessageComposer.ActiveQuoteReply = quote;
            Task send = vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);
            await vm.SelectRoomAsync(other.RoomId).ConfigureAwait(true);

            reply.SetResult(Refused(room.RoomId, clientMessageId, "chào anh"));
            await send.ConfigureAwait(true);

            Assert.Equal(string.Empty, vm.MessageComposer.ComposerText);
            Assert.Null(vm.MessageComposer.ActiveQuoteReply);
            await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
            Assert.Equal("chào anh", vm.MessageComposer.ComposerText);
            Assert.Equal(quote, vm.MessageComposer.ActiveQuoteReply);
        }
    }

    [Fact]
    public async Task LateRefusal_AfterLeavingTheRoom_KeepsAFileAsAFailedMessageOfThatRoom()
    {
        ConversationRoomItem room = Room(s_now.AddHours(5));
        ConversationRoomItem other = room with { RoomId = Guid.CreateVersion7(), Title = "Mai" };
        IWorkspaceSession session = CreateSession(room, other);
        TaskCompletionSource<ChatMessageItem> reply = new();
        Guid clientMessageId = Guid.Empty;
        _ = session.Attachments.SendAttachmentMessageAsync(default, default, default!, default!, default, default!, default).ReturnsForAnyArgs(call =>
        {
            clientMessageId = call.ArgAt<Guid>(1);
            return reply.Task;
        });
        WorkspaceViewModel vm = await OpenAsync(session, new FakeTimeProvider(s_now), picker: PickerWithImage()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);
            vm.MessageComposer.ComposerText = "gửi anh";
            Task send = vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);
            await vm.SelectRoomAsync(other.RoomId).ConfigureAwait(true);

            reply.SetResult(Refused(room.RoomId, clientMessageId, "gửi anh"));
            await send.ConfigureAwait(true);

            Assert.Equal(string.Empty, vm.MessageComposer.ComposerText);
            Assert.Empty(vm.MessageComposer.Attachments.PendingAttachments);
            Assert.DoesNotContain(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>(), static m => m.Message.Body == "gửi anh");
            await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
            ChatMessageItem failed = Assert.Single(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>(), static m => m.Message.Body == "gửi anh").Message;
            Assert.Equal(MessageDeliveryState.Failed, failed.DeliveryState);
            Assert.Equal("báo giá.png", failed.Attachment?.FileName);
        }
    }

    [Fact]
    public async Task TextTypedDuringTheSend_StaysWhenTheReplyIsRefusedAsLate()
    {
        ConversationRoomItem room = Room(s_now.AddHours(5));
        IWorkspaceSession session = CreateSession(room);
        TaskCompletionSource<ChatMessageItem> reply = new();
        Guid clientMessageId = Guid.Empty;
        _ = session.SendMessageAsync(default, default, default!, default, default, default!, default, default!).ReturnsForAnyArgs(call =>
        {
            clientMessageId = call.ArgAt<Guid>(1);
            return reply.Task;
        });
        WorkspaceViewModel vm = await OpenAsync(session, new FakeTimeProvider(s_now)).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageComposer.ComposerText = "chào anh";
            Task send = vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);
            vm.MessageComposer.ComposerText = "tin mới";

            reply.SetResult(Refused(room.RoomId, clientMessageId, "chào anh"));
            await send.ConfigureAwait(true);

            Assert.Equal("tin mới", vm.MessageComposer.ComposerText);
            Assert.Contains(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>(), static m => m.Message.Body == "chào anh");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InternalNote_IsNeverSentAsAPublicReply(bool fromSticker)
    {
        IWorkspaceSession session = CreateSession(Room(s_now.AddHours(5)));
        _ = session.SendMessageAsync(default, default, default!, default, default, default!, default, default!).ReturnsForAnyArgs(call =>
            Task.FromResult(Refused(call.ArgAt<Guid>(0), call.ArgAt<Guid>(1), call.ArgAt<string>(2)) with { IsInternalNote = call.ArgAt<bool>(4) }));
        WorkspaceViewModel vm = await OpenAsync(session, new FakeTimeProvider(s_now)).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageComposer.SetInternalNoteModeCommand.Execute(null);
            if (fromSticker)
            {
                vm.MessageComposer.StickerEmojiPicker.FilteredStickers[0].SelectCommand.Execute(null);
            }
            else
            {
                vm.MessageComposer.ComposerText = "ghi chú";
                await vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
            }

            _ = await session.ReceivedWithAnyArgs(1).SendMessageAsync(default, default, default!, default, default, default!, default, default!).ConfigureAwait(true);
            _ = await session.DidNotReceive().SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Is<bool>(static note => !note),
                Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

            // A refusal of a note is not a late reply: the note does not come back as something to send to the customer.
            Assert.Equal(string.Empty, vm.MessageComposer.ComposerText);
        }
    }

    [Fact]
    public async Task ClientSession_RefusalDecidedBeforeACustomerMessage_LeavesTheRoomOpen()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read);
        await using (f.ConfigureAwait(true))
        {
            ConversationSnapshot conversation = ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA) with
            {
                Channel = ChannelKind.FacebookPage,
                ReplyDeadlineAtUnixMs = s_now.AddYears(5).ToUnixTimeMilliseconds(),
            };
            f.PushConversation(conversation);
            List<ConversationRoomItem> changes = [];
            f.Session.CustomerConversations.OmnichannelConversationChanged += changes.Add;
            _ = f.Socket.ChannelMessages.SendChannelMessageAsync(default, default, default!, default, default!, default)
                .ReturnsForAnyArgs(_ =>
                {
                    f.PushConversation(conversation with { ReplyDeadlineAtUnixMs = conversation.ReplyDeadlineAtUnixMs + 1000 });
                    return new SendChannelMessageOutcome(OpStatus.Conflict, Guid.Empty, 0, 0, ReplyWindowClosed: true);
                });

            ChatMessageItem sent = await f.Session
                .SendMessageAsync(ChannelSessionFixture.RoomA, Guid.CreateVersion7(), "chào anh", null, false, [], false, [])
                .ConfigureAwait(true);

            Assert.True(sent.IsRefusedAsLate);
            Assert.False(changes[^1].IsReplyWindowClosed(s_now));
        }
    }

    [Fact]
    public async Task ClientSession_RemembersTheRefusal_UntilACustomerMessageMovesTheDeadline()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read);
        await using (f.ConfigureAwait(true))
        {
            ConversationSnapshot conversation = ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA) with
            {
                Channel = ChannelKind.FacebookPage,
                ReplyDeadlineAtUnixMs = s_now.AddYears(5).ToUnixTimeMilliseconds(),
            };
            f.PushConversation(conversation);
            List<ConversationRoomItem> changes = [];
            f.Session.CustomerConversations.OmnichannelConversationChanged += changes.Add;
            _ = f.Socket.ChannelMessages.SendChannelMessageAsync(default, default, default!, default, default!, default)
                .ReturnsForAnyArgs(new SendChannelMessageOutcome(OpStatus.Conflict, Guid.Empty, 0, 0, ReplyWindowClosed: true));

            ChatMessageItem sent = await f.Session
                .SendMessageAsync(ChannelSessionFixture.RoomA, Guid.CreateVersion7(), "chào anh", null, false, [], false, [])
                .ConfigureAwait(true);

            Assert.Equal(MessageDeliveryState.Failed, sent.DeliveryState);
            Assert.True(Assert.Single(changes).IsReplyWindowClosed(s_now));

            // Another change of the same conversation carries the same deadline: still refused.
            f.PushConversation(conversation with { LastMessagePreview = "nhãn mới" });
            Assert.True(changes[^1].IsReplyWindowClosed(s_now));

            f.PushConversation(conversation with { ReplyDeadlineAtUnixMs = conversation.ReplyDeadlineAtUnixMs + 1000 });
            Assert.False(changes[^1].IsReplyWindowClosed(s_now));
        }
    }

    private static ChatMessageItem Refused(Guid roomId, Guid clientMessageId, string body)
        => new()
        {
            MessageId = clientMessageId,
            ClientMessageId = clientMessageId,
            RoomId = roomId,
            RoomSeq = 0,
            SenderId = Guid.NewGuid(),
            SenderName = "Tôi",
            Body = body,
            IsMine = true,
            DeliveryState = MessageDeliveryState.Failed,
            IsRefusedAsLate = true,
        };

    private static async Task<WorkspaceViewModel> OpenAsync(IWorkspaceSession session, TimeProvider time, IUIDispatcher? dispatcher = null, FakeFilePickerService? picker = null)
    {
        WorkspaceViewModel vm = new(session, dispatcher ?? new FakeSynchronousUIDispatcher(), new LocalizationService(), picker ?? new FakeFilePickerService(), time);
        await vm.InitializeAsync().ConfigureAwait(true);
        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
        return vm;
    }

    private static FakeFilePickerService PickerWithImage()
    {
        FakeFilePickerService picker = new();
        picker.NextImages.Add(new PickedMediaFile { FileName = "báo giá.png", ContentType = "image/png", Data = new byte[16], ImageWidth = 10, ImageHeight = 10 });
        return picker;
    }

    private static ConversationRoomItem Room(DateTimeOffset replyDeadline)
        => new()
        {
            RoomId = ChannelVmFixture.Room,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.FacebookPage,
            Title = "Lan",
            ChannelContactId = ChannelVmFixture.Contact,
            LastSeq = 1,
            LastActivityAtUtc = s_now,
            ReplyDeadlineUtc = replyDeadline,
        };

    private sealed class HeldDispatcher : IUIDispatcher
    {
        private readonly List<Action> _held = [];

        public bool Hold { get; set; }

        public void Post(Action action)
        {
            if (this.Hold)
            {
                _held.Add(action);
            }
            else
            {
                action();
            }
        }

        public void Release()
        {
            this.Hold = false;
            foreach (Action action in _held.ToArray())
            {
                action();
            }

            _held.Clear();
        }
    }

    private static IWorkspaceSession CreateSession(params ConversationRoomItem[] rooms)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Create(
            new HashSet<string> { "omnichannel.conversation.read", "omnichannel.conversation.handle", "omnichannel.note.write" }));
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        _ = session.ChannelAccounts.LoadChannelAccountNoticesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChannelAccountNoticeItem>>([]));
        return session;
    }
}
