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
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>Edit and recall pushes converging into the timeline, the room preview, quotes and the per-message action flags.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed via await using.")]
public sealed class MessageActionTimelineTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000f001");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000f100");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000f101");
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 13, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task StalePushWithLowerModSeq_DoesNotOverwriteNewerSnapshot()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(4) with { Body = string.Empty, IsRecalled = true, ModSeq = 9 });
            h.Raise(Msg(4, "late edit") with { IsEdited = true, ModSeq = 6 });

            MessageEntryViewModel entry = h.Entry(4);
            Assert.True(entry.IsRecalled);
            Assert.DoesNotContain("late edit", entry.Model.Content.ShownBody, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task EditPush_ReplacesBodyAndSetsEditedWithoutIncrementingUnread()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(2, "đã chỉnh") with { IsEdited = true, ModSeq = 5 });

            MessageEntryViewModel entry = h.Entry(2);
            Assert.Equal("đã chỉnh", entry.Model.Content.ShownBody);
            Assert.True(entry.IsEdited);
            Assert.Equal(0, h.Vm.ConversationList.Conversations.Single().UnreadCount);
            Assert.Equal(4, h.Bodies().Count);
        }
    }

    [Fact]
    public async Task RecallPush_ShowsTombstoneAndClearsAttachment()
    {
        ChatMessageItem withAttachment = Msg(4) with
        {
            Attachment = new ChatAttachmentPreview
            {
                ObjectId = Guid.NewGuid(),
                FileName = "a.pdf",
                FileSizeLabel = "1 KB",
                PreviewTitle = "a.pdf",
                PreviewSummary = "pdf",
                IsImage = false,
            },
        };
        Harness h = await Harness.CreateAsync(messages: [Msg(1), Msg(2), Msg(3), withAttachment]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.True(h.Entry(4).HasAttachment);

            h.Raise(Msg(4) with { Body = string.Empty, IsRecalled = true, Attachment = null, ModSeq = 7 });

            MessageEntryViewModel entry = h.Entry(4);
            Assert.True(entry.IsRecalled);
            Assert.False(entry.HasAttachment);
            Assert.Equal(h.Loc.Get("MessageRecalledTombstone"), entry.RecalledText);
        }
    }

    [Fact]
    public async Task RecallPushOfLatestMessage_SetsRoomPreviewToRecalledShortText()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(4) with { Body = string.Empty, IsRecalled = true, ModSeq = 7 });

            Assert.Equal(h.Loc.Get("MessageRecalledShort"), h.Vm.ConversationList.Conversations.Single().PreviewText);
        }
    }

    [Fact]
    public async Task EditPushOfOldMessage_DoesNotRegressRoomPreview()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(5));
            h.Raise(Msg(2, "old edited") with { IsEdited = true, ModSeq = 5 });

            Assert.Equal("m5", h.Vm.ConversationList.Conversations.Single().PreviewText);
        }
    }

    [Fact]
    public async Task ReplyQuote_TargetRecalled_ShowsRecalledSnippetNotBody()
    {
        Guid target = Msg(3).MessageId;
        ChatMessageItem reply = Msg(5, "trả lời") with { QuoteReply = new QuoteReplyPreview(target, "Peer", "m3") };
        Harness h = await Harness.CreateAsync(messages: [Msg(1), Msg(2), Msg(3), Msg(4), reply]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(3) with { Body = string.Empty, IsRecalled = true, ModSeq = 8 });

            MessageEntryViewModel entry = h.Entry(5);
            Assert.Equal(h.Loc.Get("MessageRecalledShort"), entry.QuoteSnippet);
            Assert.DoesNotContain("m3", entry.QuoteSnippet, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ReplyQuote_TargetEdited_ShowsEditedBodyAfterRebuild()
    {
        Guid target = Msg(3).MessageId;
        ChatMessageItem reply = Msg(5, "trả lời") with { QuoteReply = new QuoteReplyPreview(target, "Peer", "m3") };
        Harness h = await Harness.CreateAsync(messages: [Msg(1), Msg(2), Msg(3), Msg(4), reply]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(3, "nội dung mới") with { IsEdited = true, ModSeq = 8 });

            Assert.Equal("nội dung mới", h.Entry(5).QuoteSnippet);
        }
    }

    [Fact]
    public async Task EditedLabel_RendersParenthesizedInViAndEn()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(2, "x") with { IsEdited = true, ModSeq = 5 });
            Assert.Equal("(đã chỉnh sửa)", h.Entry(2).EditedText);

            h.Loc.Locale = AppLocale.English;
            h.Raise(Msg(2, "y") with { IsEdited = true, ModSeq = 6 });
            Assert.Equal("(edited)", h.Entry(2).EditedText);
        }
    }

    [Fact]
    public async Task CanEditAndCanRecall_FlagsFollowAuthorshipRecalledAndAttachmentRules()
    {
        ChatMessageItem attachmentMine = Msg(3, "file", isMine: true) with
        {
            Attachment = new ChatAttachmentPreview
            {
                ObjectId = Guid.NewGuid(),
                FileName = "a.pdf",
                FileSizeLabel = "1 KB",
                PreviewTitle = "a.pdf",
                PreviewSummary = "pdf",
                IsImage = false,
            },
        };
        ChatMessageItem oldMine = Msg(2, "old", isMine: true) with { CreatedAtUtc = s_now.AddDays(-3) };
        ChatMessageItem recalledMine = Msg(4, string.Empty, isMine: true) with { IsRecalled = true };
        Harness h = await Harness.CreateAsync(messages: [Msg(1), oldMine, attachmentMine, recalledMine, Msg(5, "mine", isMine: true)]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            MessageEntryViewModel other = h.Entry(1);
            Assert.False(other.CanEditMessage);
            Assert.False(other.CanRecallMessage);

            MessageEntryViewModel old = h.Entry(2);
            Assert.True(old.CanEditMessage);
            Assert.False(old.CanRecallMessage);

            MessageEntryViewModel file = h.Entry(3);
            Assert.False(file.CanEditMessage);
            Assert.True(file.CanRecallMessage);

            MessageEntryViewModel gone = h.Entry(4);
            Assert.False(gone.CanEditMessage);
            Assert.False(gone.CanRecallMessage);

            MessageEntryViewModel fresh = h.Entry(5);
            Assert.True(fresh.CanEditMessage);
            Assert.True(fresh.CanRecallMessage);
        }

        Harness moderator = await Harness.CreateAsync(role: RoomMemberRole.Moderator).ConfigureAwait(true);
        await using (moderator.Vm.ConfigureAwait(true))
        {
            Assert.False(moderator.Entry(1).CanEditMessage);
            Assert.True(moderator.Entry(1).CanRecallMessage);
        }
    }

    [Fact]
    public async Task RecallCommand_CallsSessionAndLeavesLocalRowToThePush()
    {
        Harness h = await Harness.CreateAsync(messages: [Msg(1), Msg(2), Msg(3), Msg(4, "mine", isMine: true)]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            _ = h.Session.RecallMessageAsync(s_room, Msg(4).MessageId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));

            h.Entry(4).RecallMessageCommand!.Execute(null);
            Assert.True(h.Vm.MessageTimeline.MessageActions.IsRecallOpen);

            await h.Vm.MessageTimeline.MessageActions.ConfirmRecallCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await h.Session.Received(1).RecallMessageAsync(s_room, Msg(4).MessageId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.False(h.Vm.MessageTimeline.MessageActions.IsRecallOpen);
            Assert.False(h.Entry(4).IsRecalled);
            Assert.Equal("mine", h.Entry(4).Model.Content.ShownBody);
        }
    }

    [Fact]
    public async Task EditCommand_NonOkStatus_KeepsDialogOpenWithLocalizedError()
    {
        Harness h = await Harness.CreateAsync(messages: [Msg(1), Msg(2), Msg(3), Msg(4, "mine", isMine: true)]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            _ = h.Session.EditMessageAsync(s_room, Msg(4).MessageId, "sửa", Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Forbidden));

            h.Entry(4).EditMessageCommand!.Execute(null);
            Assert.True(h.Vm.MessageTimeline.MessageActions.IsEditOpen);
            Assert.Equal("mine", h.Vm.MessageTimeline.MessageActions.EditDraft);

            h.Vm.MessageTimeline.MessageActions.EditDraft = "sửa";
            await h.Vm.MessageTimeline.MessageActions.SaveEditCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(h.Vm.MessageTimeline.MessageActions.IsEditOpen);
            Assert.Equal(h.Loc.OmnichannelErrorNoPermission, h.Vm.MessageTimeline.MessageActions.Error);
        }
    }

    private static ChatMessageItem Msg(long seq, string? body = null, bool isMine = false)
        => new()
        {
            MessageId = Guid.Parse($"01930000-0000-7000-8000-{seq:x12}"),
            RoomId = s_room,
            RoomSeq = seq,
            SenderId = isMine ? s_me : s_peer,
            SenderName = isMine ? "Tôi" : "Peer",
            IsMine = isMine,
            Body = body ?? ("m" + seq),
            CreatedAtUtc = s_now.AddMinutes(seq - 10),
        };

    private sealed class Harness
    {
        private readonly Action<ChatMessageItem> _raise;

        private Harness(IWorkspaceSession session, WorkspaceViewModel vm, LocalizationService loc, Action<ChatMessageItem> raise)
        {
            this.Session = session;
            this.Vm = vm;
            this.Loc = loc;
            _raise = raise;
        }

        public IWorkspaceSession Session { get; }

        public WorkspaceViewModel Vm { get; }

        public LocalizationService Loc { get; }

        public void Raise(ChatMessageItem message) => _raise(message);

        public List<string> Bodies()
            => [.. this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Select(static m => m.Model.Content.ShownBody)];

        public MessageEntryViewModel Entry(long seq)
        {
            Guid id = Msg(seq).MessageId;
            return this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == id);
        }

        public static async Task<Harness> CreateAsync(IReadOnlyList<ChatMessageItem>? messages = null, RoomMemberRole role = RoomMemberRole.Member)
        {
            IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
            _ = session.Account.Returns(new ServerAccountDescriptor
            {
                ScopeKey = "0123456789abcdef",
                Server = new PinnedServerEndpoint
                {
                    HostKey = "chat.example.test:443",
                    WebSocketUrl = "wss://chat.example.test/ws/",
                    ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                },
                OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
                OrganizationName = "Organization",
                OrganizationSlug = "organization",
                MemberId = s_me,
                DisplayName = "Tôi",
            });
            IReadOnlyList<ChatMessageItem> initial = messages ?? [Msg(1), Msg(2), Msg(3), Msg(4)];
            ConversationRoomItem room = new()
            {
                RoomId = s_room,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "kênh",
                MyRole = role,
                LastSeq = initial.Max(static m => m.RoomSeq),
                LastReadSeq = initial.Max(static m => m.RoomSeq),
                LastActivityAtUtc = s_now,
            };
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
            _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>()).Returns(Task.FromResult(initial));
            _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            LocalizationService loc = new();
            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), loc, new InMemoryFilePickerService(), new FakeTimeProvider(s_now));
            await vm.InitializeAsync().ConfigureAwait(true);
            vm.MessageTimeline.UpdateScrollAtBottom(false);
            return new Harness(session, vm, loc, m => session.MessageReceived += NSubstitute.Raise.Event<Action<ChatMessageItem>>(m));
        }
    }
}
