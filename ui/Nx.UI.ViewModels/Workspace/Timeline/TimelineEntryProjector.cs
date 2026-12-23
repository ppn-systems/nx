// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>
/// Stateless projector transforming domain <see cref="ChatMessageItem"/> lists into grouped timeline
/// view-model entries with date separators, unread dividers, 5-minute continuations, and action commands.
/// </summary>
internal static class TimelineEntryProjector
{
    private const int QuoteSnippetMaxLength = 120;
    private const string UnreadKey = "unread";
    private const string WelcomeKey = "welcome";
    private const string StartKey = "history-start";

    /// <summary>
    /// Builds the rows. A row of <paramref name="previous"/> (the same room) is returned again when what it shows did not
    /// change, and a rebuilt message row keeps its attachment card.
    /// </summary>
    public static List<TimelineEntryViewModel> Project(
        ConversationRoomItem room,
        IReadOnlyList<ChatMessageItem> messages,
        TimelineProjectionContext context,
        IReadOnlyList<TimelineEntryViewModel> previous)
    {
        Dictionary<object, TimelineEntryViewModel> previousRows = new(previous.Count);
        for (int k = 0; k < previous.Count; k++)
        {
            previousRows[previous[k].RowKey] = previous[k];
        }

        LocalizationService loc = context.Loc;
        TimelineLabels labels = context.Labels;
        Dictionary<Guid, ChatMessageItem> byId = new(messages.Count);
        DateTime[] localDates = new DateTime[messages.Count];
        for (int k = 0; k < messages.Count; k++)
        {
            byId[messages[k].MessageId] = messages[k];
            localDates[k] = messages[k].CreatedAtUtc.ToLocalTime().Date;
        }

        ReactionPalette? reactionPalette = ReactionBarBuilder.PaletteOf(room);
        List<string>? directoryNames = room.Section != WorkspaceSection.InternalChat
            ? [.. context.MentionDirectory.Values]
            : null;

        bool isChannelOrOmni = room.Kind != ConversationKind.Direct;
        List<TimelineEntryViewModel> entries = [];

        Guid lastOutgoingMessageId = Guid.Empty;
        for (int i = messages.Count - 1; i >= 0; i--)
        {
            ChatMessageItem candidate = messages[i];
            if (!candidate.IsSystem && !candidate.IsKept && candidate.IsMine && !candidate.IsInternalNote)
            {
                lastOutgoingMessageId = candidate.MessageId;
                break;
            }
        }

        // The start is said once, and only where it is: not above rows that older ones are known to precede.
        bool atStart = context.Coverage is { Paged: true, ReachedStart: true };
        bool beyondFirstPage = context.Coverage is { Paged: true, ReachedStart: false };
        if (room.Kind is ConversationKind.PublicChannel or ConversationKind.PrivateChannel)
        {
            if (!beyondFirstPage)
            {
                entries.Add(Welcome(room, context, previousRows));
            }
        }
        else if (atStart)
        {
            string start = loc.Get("HistoryStart");
            entries.Add(previousRows.GetValueOrDefault(StartKey) is HistoryStartEntryViewModel held && held.Label == start
                ? held
                : new HistoryStartEntryViewModel(start) { RowKey = StartKey });
        }

        IReadOnlyList<State.SeqGap> gaps = context.Coverage?.Gaps ?? [];
        int nextGap = 0;
        Guid lastShown = Guid.Empty;
        // Whether a gap stands right above the message: rows on two sides of one are not one group.
        bool[] gapAbove = new bool[messages.Count + 1];
        for (int i = 0, g = 0; i < messages.Count; i++)
        {
            while (g < gaps.Count && messages[i].RoomSeq >= gaps[g].High)
            {
                gapAbove[i] = true;
                g++;
            }
        }

        DateTime? lastDate = null;
        Dictionary<DateTime, int> separatorsOfDate = [];
        bool unreadInserted = false;

        for (int i = 0; i < messages.Count; i++)
        {
            ChatMessageItem msg = messages[i];
            DateTime msgLocalDate = localDates[i];

            while (nextGap < gaps.Count && msg.RoomSeq >= gaps[nextGap].High)
            {
                entries.Add(Gap(gaps[nextGap++], lastShown, msg.MessageId, room, context, previousRows));
            }

            lastShown = msg.MessageId;

            if (lastDate != msgLocalDate)
            {
                lastDate = msgLocalDate;
                string header = RelativeTimeFormatter.FormatDateHeader(msg.CreatedAtUtc, context.NowUtc, loc);
                // A late message can bring an earlier day back further down, so the date alone is not a unique key.
                int occurrence = separatorsOfDate.GetValueOrDefault(msgLocalDate);
                separatorsOfDate[msgLocalDate] = occurrence + 1;
                (DateTime, int) separatorKey = (msgLocalDate, occurrence);
                entries.Add(previousRows.GetValueOrDefault(separatorKey) is DateSeparatorEntryViewModel date && date.Label == header
                    ? date
                    : new DateSeparatorEntryViewModel(header) { RowKey = separatorKey });
            }

            if (!unreadInserted && room.UnreadCount > 0 && msg.RoomSeq > room.LastReadSeq && !msg.IsMine)
            {
                unreadInserted = true;
                entries.Add(previousRows.GetValueOrDefault(UnreadKey) is UnreadDividerEntryViewModel unread && unread.Label == labels.UnreadDivider
                    ? unread
                    : new UnreadDividerEntryViewModel(labels.UnreadDivider) { RowKey = UnreadKey });
            }

            if (msg.IsSystem)
            {
                string clock = RelativeTimeFormatter.FormatClock(msg.CreatedAtUtc);
                entries.Add(previousRows.GetValueOrDefault(msg.MessageId) is SystemEventEntryViewModel system && system.Text == msg.Body && system.TimestampText == clock
                    ? system
                    : new SystemEventEntryViewModel(msg.Body, clock) { RowKey = msg.MessageId });
                continue;
            }

            bool isPlaceholder = MessageBodyDisplay.IsPlaceholder(msg.Body, room.ExternalChannel);
            string shownBody = MessageBodyDisplay.Resolve(msg.Body, room.ExternalChannel, loc);

            bool isContinuation = false;
            if (i > 0 && !gapAbove[i])
            {
                ChatMessageItem prev = messages[i - 1];
                isContinuation = !prev.IsSystem
                    && prev.SenderId == msg.SenderId
                    && prev.IsInternalNote == msg.IsInternalNote
                    && localDates[i - 1] == msgLocalDate
                    && (msg.CreatedAtUtc - prev.CreatedAtUtc).TotalMinutes <= 5.0;
            }

            bool isLastInGroup = true;
            if (i + 1 < messages.Count && !gapAbove[i + 1])
            {
                ChatMessageItem next = messages[i + 1];
                isLastInGroup = next.IsSystem
                    || next.SenderId != msg.SenderId
                    || next.IsInternalNote != msg.IsInternalNote
                    || localDates[i + 1] != msgLocalDate
                    || (next.CreatedAtUtc - msg.CreatedAtUtc).TotalMinutes > 5.0;
            }

            bool showSenderHeader = !msg.IsMine && !isContinuation && (isChannelOrOmni || msg.IsInternalNote);
            bool showAvatar = !msg.IsMine && !msg.IsInternalNote && isLastInGroup;
            bool showAvatarSpacer = !msg.IsMine && !msg.IsInternalNote && !isLastInGroup;

            bool isStarred = context.StarredMessageIds.Contains(msg.MessageId);
            MessageQuote? quoteCard = null;
            if (msg.QuoteReply is { } quote)
            {
                string quoteAuthor = quote.AuthorName;
                // Empty once the quoted message left this member's view: the stored text went with it.
                string quoteSnippet = quote.Snippet.Length > 0 ? quote.Snippet : loc.Get("QuoteOriginalSnippetFallback");
                if (byId.TryGetValue(quote.TargetMessageId, out ChatMessageItem? target))
                {
                    quoteAuthor = target.SenderName;
                    string targetBody = MessageBodyDisplay.Resolve(target.Body, room.ExternalChannel, loc);
                    quoteSnippet = target.IsRecalled
                        ? labels.RecalledShort
                        : (targetBody.Length > QuoteSnippetMaxLength
                            ? string.Concat(targetBody.AsSpan(0, QuoteSnippetMaxLength), "…")
                            : targetBody);
                }

                quoteCard = new MessageQuote(quote.TargetMessageId, quoteAuthor, quoteSnippet);
            }

            // The failure line says what the pill would; a row that has the line keeps its footer tick instead.
            string failureText = FormatFailureText(msg, labels);
            bool isLatestOwn = msg.MessageId == lastOutgoingMessageId;
            bool hasPill = isLatestOwn && failureText.Length == 0;
            string pillText = hasPill ? context.SeenByLabelOf(msg.MessageId) ?? FormatBottomDeliveryLabel(msg, labels) : string.Empty;
            MessageRowModel model = new(
                msg,
                new MessageHeader(
                    VietnameseTextFolder.ExtractInitials(msg.SenderName),
                    !msg.IsMine && !isContinuation && (isChannelOrOmni || msg.IsInternalNote),
                    !msg.IsMine && !msg.IsInternalNote && isLastInGroup,
                    !msg.IsMine && !msg.IsInternalNote && !isLastInGroup,
                    room.HighlightAdminMessages && context.AdminSenderIds.Contains(msg.SenderId)),
                quoteCard,
                new MessageDelivery(
                    MapDeliveryTick(msg),
                    msg.IsMine ? FormatBottomDeliveryLabel(msg, labels) : string.Empty,
                    hasPill && pillText.Length > 0,
                    pillText,
                    failureText),
                new MessageContent(
                    shownBody,
                    isPlaceholder,
                    msg.IsRecalled || isPlaceholder || string.IsNullOrEmpty(msg.Body)
                        ? []
                        : MentionSpanResolver.Tokenize(msg, room, context.MentionDirectory, directoryNames),
                    isStarred,
                    isLastInGroup || msg.IsEdited || msg.IsPinned || isStarred || (isLatestOwn && !hasPill)),
                new MessageRowRights(
                    room.RoomId,
                    !msg.IsKept && MessageActionPolicy.CanEdit(room, msg),
                    !msg.IsKept && MessageActionPolicy.CanRecall(room, msg, context.NowUtc, context.RecallAuthority),
                    !msg.IsKept && ReactionBarBuilder.OffersPicker(room, msg),
                    !room.IsExternalSendUnavailable && GroupConversationPolicy.AllowsReaction(room),
                    room is { Section: not WorkspaceSection.Omnichannel, IsSharingBlocked: true },
                    room.IsOverseeReadOnly,
                    reactionPalette,
                    room.IsOverseeReadOnly || RoomPostingRule.MayPost(room)),
                labels);

            entries.Add(Row(model, context, previousRows.GetValueOrDefault(msg.MessageId) as MessageEntryViewModel));
        }

        return entries;
    }

    private static HistoryGapEntryViewModel Gap(
        State.SeqGap gap,
        Guid above,
        Guid below,
        ConversationRoomItem room,
        TimelineProjectionContext context,
        Dictionary<object, TimelineEntryViewModel> previousRows)
    {
        (string, int) key = ("gap", gap.Id);
        string action = context.Loc.Get("HistoryGapLoad");
        HistoryGapEntryViewModel entry = previousRows.GetValueOrDefault(key) is HistoryGapEntryViewModel held && held.ActionText == action
            ? held
            : new HistoryGapEntryViewModel(gap.Id, action, context.Loc.HistoryLoading, context.Loc.HistoryFailed, room is { IsOverseeReadOnly: false, ExternalChannel: null }, context.LoadGap) { RowKey = key };
        entry.MessageAbove = above;
        entry.MessageBelow = below;
        return entry;
    }

    private static GroupWelcomeEntryViewModel Welcome(
        ConversationRoomItem room,
        TimelineProjectionContext context,
        Dictionary<object, TimelineEntryViewModel> previousRows)
    {
        LocalizationService loc = context.Loc;
        string invite = loc.Get("WelcomeCardInvitePrompt");
        if (previousRows.GetValueOrDefault(WelcomeKey) is GroupWelcomeEntryViewModel welcome
            && welcome.Title == room.Title
            && welcome.ColorIndex == room.AvatarColorIndex
            && welcome.InvitePrompt == invite)
        {
            welcome.AvatarBytes = context.RoomAvatarBytes;
            return welcome;
        }

        return new GroupWelcomeEntryViewModel(
            room.Title,
            VietnameseTextFolder.ExtractInitials(room.Title),
            room.AvatarColorIndex,
            context.RoomAvatarBytes,
            invite,
            loc.Get("WelcomeCardMentionPrompt"),
            loc.Get("WelcomeCardReplyPrompt"),
            context.OpenInviteMembers)
        { RowKey = WelcomeKey };
    }

    private static MessageEntryViewModel Row(MessageRowModel model, TimelineProjectionContext context, MessageEntryViewModel? previous)
    {
        ChatMessageItem msg = model.Message;
        AttachmentCardViewModel? card = null;
        if (msg.Attachment is { } attachment)
        {
            if (previous?.Card is { } kept && kept.ObjectId == attachment.ObjectId && kept.FileName == attachment.FileName)
            {
                card = kept;
                card.Labels = context.Labels;
                if (!ReferenceEquals(previous.AttachmentImageBytes, attachment.ImageBytes))
                {
                    card.RefreshCachedState();
                }
            }
            else
            {
                card = new AttachmentCardViewModel(
                    attachment.ObjectId,
                    attachment.FileName,
                    context.Labels,
                    context.DownloadObjectBytes,
                    context.VideoPlayback,
                    context.IsCachedLocally);
            }

            card.IsAttachmentPreviewLoaded = context.AutoPreloadMedia || context.ManuallyLoadedAttachments.Contains(msg.MessageId);
            card.LocalSavedPath = context.SavedPathOf(msg.MessageId);
        }

        if (previous is not null && ReferenceEquals(previous.Card, card) && previous.Model.IsSameRow(model))
        {
            // A rebuild ends the jump highlight, as it did when every row was new.
            previous.IsHighlighted = false;
            return previous;
        }

        return new MessageEntryViewModel(model, card, context.Actions);
    }

    private static DeliveryTickKind MapDeliveryTick(ChatMessageItem msg)
        => msg.IsMine
            ? msg.DeliveryState switch
            {
                MessageDeliveryState.Sent => DeliveryTickKind.Sent,
                MessageDeliveryState.Seen => DeliveryTickKind.Delivered,
                MessageDeliveryState.Failed => DeliveryTickKind.Alert,
                MessageDeliveryState.PartiallySent => DeliveryTickKind.Alert,
                MessageDeliveryState.NotConfirmed => DeliveryTickKind.Alert,
                MessageDeliveryState.Sending => DeliveryTickKind.None,
                _ => DeliveryTickKind.Sent,
            }
            : DeliveryTickKind.None;

    // A partly delivered message must not read as not sent at all, so its general text is the partial one. A number this build
    // does not know (a row read back from the local store is not mapped again) reads as the general text.
    private static string FormatFailureText(ChatMessageItem msg, TimelineLabels labels)
        => msg.FailureReason switch
        {
            MessageFailureReason.None => string.Empty,
            MessageFailureReason.ReplyWindowClosed
                or MessageFailureReason.Throttled
                or MessageFailureReason.AccountReconnectRequired
                or MessageFailureReason.RecipientUnreachable
                or MessageFailureReason.AttachmentRefused
                or MessageFailureReason.OutcomeUnknown => labels.FailureReasons[msg.FailureReason],
            MessageFailureReason.Other or _ => msg.DeliveryState == MessageDeliveryState.PartiallySent
                ? labels.FailureOtherPartial
                : labels.FailureReasons[MessageFailureReason.Other],
        };

    private static string FormatBottomDeliveryLabel(ChatMessageItem msg, TimelineLabels labels)
        => msg.DeliveryState switch
        {
            MessageDeliveryState.Failed or MessageDeliveryState.PartiallySent
                when msg.FailureReason == MessageFailureReason.OutcomeUnknown => labels.DeliveryNotConfirmed,
            MessageDeliveryState.Seen => labels.DeliverySeen,
            MessageDeliveryState.Sent => labels.DeliverySent,
            MessageDeliveryState.Failed => labels.DeliveryFailed,
            MessageDeliveryState.NotConfirmed => labels.DeliveryNotConfirmed,
            MessageDeliveryState.Sending => labels.DeliverySending,
            MessageDeliveryState.PartiallySent => labels.DeliveryPartiallySent,
            _ => labels.DeliverySent,
        };
}
