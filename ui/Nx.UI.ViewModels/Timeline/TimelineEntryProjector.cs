// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Timeline;

/// <summary>
/// Stateless projector transforming domain <see cref="ChatMessageItem"/> lists into grouped timeline
/// view-model entries with date separators, unread dividers, 5-minute continuations, and action commands.
/// </summary>
internal static class TimelineEntryProjector
{
    public static List<TimelineEntryViewModel> Project(
        ConversationRoomItem room,
        IReadOnlyList<ChatMessageItem> messages,
        DateTimeOffset nowUtc,
        LocalizationService loc,
        bool autoPreloadMediaOnSync,
        IReadOnlySet<Guid> manuallyLoadedAttachments,
        Func<Guid, Guid, string, Task> toggleReactionAsync,
        Action<Guid, string, string> startQuoteReply,
        Action<Guid> jumpToMessage,
        Action<Guid> markAttachmentLoaded)
    {
        bool isChannelOrOmni = room.Kind != ConversationKind.Direct;
        List<TimelineEntryViewModel> entries = [];
        DateTime? lastDate = null;
        bool unreadInserted = false;

        for (int i = 0; i < messages.Count; i++)
        {
            ChatMessageItem msg = messages[i];
            DateTime msgLocalDate = msg.CreatedAtUtc.ToLocalTime().Date;

            if (lastDate != msgLocalDate)
            {
                lastDate = msgLocalDate;
                entries.Add(new DateSeparatorEntryViewModel(
                    string.Create(CultureInfo.InvariantCulture, $"date-{msgLocalDate:yyyyMMdd}"),
                    RelativeTimeFormatter.FormatDateHeader(msg.CreatedAtUtc, nowUtc, loc)));
            }

            if (!unreadInserted && room.UnreadCount > 0 && msg.RoomSeq > room.LastReadSeq && !msg.IsMine)
            {
                unreadInserted = true;
                entries.Add(new UnreadDividerEntryViewModel(
                    "unread-divider",
                    loc.Get("UnreadMessagesDivider")));
            }

            if (msg.IsSystem)
            {
                entries.Add(new SystemEventEntryViewModel(
                    msg.MessageId.ToString("N"),
                    msg.Body,
                    RelativeTimeFormatter.FormatClock(msg.CreatedAtUtc)));
                continue;
            }

            bool isContinuation = false;
            if (i > 0)
            {
                ChatMessageItem prev = messages[i - 1];
                isContinuation = !prev.IsSystem
                    && prev.SenderId == msg.SenderId
                    && prev.IsInternalNote == msg.IsInternalNote
                    && prev.CreatedAtUtc.ToLocalTime().Date == msgLocalDate
                    && (msg.CreatedAtUtc - prev.CreatedAtUtc).TotalMinutes <= 5.0;
            }

            bool isLastInGroup = true;
            if (i + 1 < messages.Count)
            {
                ChatMessageItem next = messages[i + 1];
                isLastInGroup = next.IsSystem
                    || next.SenderId != msg.SenderId
                    || next.IsInternalNote != msg.IsInternalNote
                    || next.CreatedAtUtc.ToLocalTime().Date != msgLocalDate
                    || (next.CreatedAtUtc - msg.CreatedAtUtc).TotalMinutes > 5.0;
            }

            bool showSenderHeader = !msg.IsMine && !isContinuation && (isChannelOrOmni || msg.IsInternalNote);
            bool showAvatar = !msg.IsMine && !msg.IsInternalNote && isLastInGroup;
            bool showAvatarSpacer = !msg.IsMine && !msg.IsInternalNote && !isLastInGroup;

            string clock = RelativeTimeFormatter.FormatClock(msg.CreatedAtUtc);
            string deliveryGlyph = FormatDeliveryGlyph(msg);

            List<ReactionChipViewModel> reactionVms = new(msg.Reactions.Count);
            for (int rIdx = 0; rIdx < msg.Reactions.Count; rIdx++)
            {
                ReactionSummaryItem r = msg.Reactions[rIdx];
                string capturedEmoji = r.Emoji;
                Guid capturedMsgId = msg.MessageId;
                Guid capturedRoomId = room.RoomId;
                reactionVms.Add(new ReactionChipViewModel(
                    r.Emoji,
                    r.Count,
                    r.ReactedByMe,
                    new AsyncRelayCommand(() => toggleReactionAsync(capturedRoomId, capturedMsgId, capturedEmoji))));
            }

            string recalledShort = loc.Get("MessageRecalledShort");
            string accessibleSummary = string.Create(
                CultureInfo.InvariantCulture,
                $"{msg.SenderName}, {clock}, {(msg.IsRecalled ? recalledShort : msg.Body)}");

            Guid msgIdForActions = msg.MessageId;
            string senderForReply = msg.SenderName;
            string bodyForReply = msg.IsRecalled ? recalledShort : msg.Body;
            Guid quoteTarget = msg.QuoteReply?.TargetMessageId ?? Guid.Empty;
            bool isPreviewLoaded = msg.Attachment is not null
                && (autoPreloadMediaOnSync || manuallyLoadedAttachments.Contains(msg.MessageId));

            entries.Add(new MessageEntryViewModel(
                msg.MessageId.ToString("N"),
                msg.MessageId,
                msg.RoomSeq,
                msg.IsMine,
                msg.IsInternalNote,
                showSenderHeader,
                showAvatar,
                showAvatarSpacer,
                isContinuation,
                msg.SenderName,
                VietnameseTextFolder.ExtractInitials(msg.SenderName),
                msg.SenderColorIndex,
                msg.Body,
                msg.IsRecalled,
                loc.Get("MessageRecalledTombstone"),
                msg.QuoteReply is not null,
                msg.QuoteReply?.AuthorName ?? string.Empty,
                msg.QuoteReply?.Snippet ?? string.Empty,
                quoteTarget,
                reactionVms,
                clock,
                msg.IsEdited,
                loc.Get("MessageEditedLabel"),
                deliveryGlyph,
                msg.MentionsMe,
                accessibleSummary,
                loc.Get("ReplyActionLabel"),
                loc.Get("QuoteReplyTooltip"),
                loc.Get("QuickReactHeartAccessibleName"),
                loc.Get("InternalNoteCardPrefix"),
                new RelayCommand(() => startQuoteReply(msgIdForActions, senderForReply, bodyForReply)),
                new RelayCommand(() => jumpToMessage(quoteTarget)),
                new AsyncRelayCommand<string>(emoji => string.IsNullOrEmpty(emoji)
                    ? Task.CompletedTask
                    : toggleReactionAsync(room.RoomId, msgIdForActions, emoji)),
                msg.Attachment,
                isPreviewLoaded,
                loc.Get("AttachmentLoadPreviewButton"),
                loc.Get("AttachmentImageBadge"),
                () => markAttachmentLoaded(msgIdForActions)));
        }

        return entries;
    }

    private static string FormatDeliveryGlyph(ChatMessageItem msg)
        => msg.IsMine
            ? msg.DeliveryState switch
            {
                MessageDeliveryState.Sending => "…",
                MessageDeliveryState.Sent => "✓",
                MessageDeliveryState.Seen => "✓✓",
                MessageDeliveryState.Failed => "!",
                _ => "✓",
            }
            : string.Empty;
}
