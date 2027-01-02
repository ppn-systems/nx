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
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.MessageActions;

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
        TimelineHarness h = await CreateAsync().ConfigureAwait(true);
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
        TimelineHarness h = await CreateAsync().ConfigureAwait(true);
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
        TimelineHarness h = await CreateAsync(messages: [Msg(1), Msg(2), Msg(3), withAttachment]).ConfigureAwait(true);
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
        TimelineHarness h = await CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(4) with { Body = string.Empty, IsRecalled = true, ModSeq = 7 });

            Assert.Equal(h.Loc.Get("MessageRecalledShort"), h.Vm.ConversationList.Conversations.Single().PreviewText);
        }
    }

    [Fact]
    public async Task EditPushOfOldMessage_DoesNotRegressRoomPreview()
    {
        TimelineHarness h = await CreateAsync().ConfigureAwait(true);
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
        TimelineHarness h = await CreateAsync(messages: [Msg(1), Msg(2), Msg(3), Msg(4), reply]).ConfigureAwait(true);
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
        TimelineHarness h = await CreateAsync(messages: [Msg(1), Msg(2), Msg(3), Msg(4), reply]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(3, "nội dung mới") with { IsEdited = true, ModSeq = 8 });

            Assert.Equal("nội dung mới", h.Entry(5).QuoteSnippet);
        }
    }

    [Fact]
    public async Task EditedLabel_FollowsTheLanguage()
    {
        TimelineHarness h = await CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(2, "x") with { IsEdited = true, ModSeq = 5 });
            Assert.Equal("Đã sửa", h.Entry(2).EditedText);

            h.Loc.Locale = AppLocale.English;
            h.Raise(Msg(2, "y") with { IsEdited = true, ModSeq = 6 });
            Assert.Equal("Edited", h.Entry(2).EditedText);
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
        TimelineHarness h = await CreateAsync(messages: [Msg(1), oldMine, attachmentMine, recalledMine, Msg(5, "mine", isMine: true)]).ConfigureAwait(true);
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

        TimelineHarness moderator = await CreateAsync(role: RoomMemberRole.Moderator).ConfigureAwait(true);
        await using (moderator.Vm.ConfigureAwait(true))
        {
            Assert.False(moderator.Entry(1).CanEditMessage);
            Assert.True(moderator.Entry(1).CanRecallMessage);
        }
    }

    [Fact]
    public async Task RecallCommand_CallsSessionAndLeavesLocalRowToThePush()
    {
        TimelineHarness h = await CreateAsync(messages: [Msg(1), Msg(2), Msg(3), Msg(4, "mine", isMine: true)]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            _ = h.Session.MessageActions.RecallMessageAsync(s_room, Msg(4).MessageId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));

            h.Entry(4).RecallMessageCommand!.Execute(null);
            Assert.True(h.Vm.MessageTimeline.MessageActions.IsRecallOpen);

            await h.Vm.MessageTimeline.MessageActions.ConfirmRecallCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await h.Session.MessageActions.Received(1).RecallMessageAsync(s_room, Msg(4).MessageId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.False(h.Vm.MessageTimeline.MessageActions.IsRecallOpen);
            Assert.False(h.Entry(4).IsRecalled);
            Assert.Equal("mine", h.Entry(4).Model.Content.ShownBody);
        }
    }

    [Fact]
    public async Task EditCommand_NonOkStatus_KeepsDialogOpenWithLocalizedError()
    {
        TimelineHarness h = await CreateAsync(messages: [Msg(1), Msg(2), Msg(3), Msg(4, "mine", isMine: true)]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            _ = h.Session.MessageActions.EditMessageAsync(s_room, Msg(4).MessageId, "sửa", Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Forbidden));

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

    private static Task<TimelineHarness> CreateAsync(IReadOnlyList<ChatMessageItem>? messages = null, RoomMemberRole role = RoomMemberRole.Member)
    {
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
        return TimelineHarness.OpenAsync(s_me, room, initial, s_now);
    }
}
