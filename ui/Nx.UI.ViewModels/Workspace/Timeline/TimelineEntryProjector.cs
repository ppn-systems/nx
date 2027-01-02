// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Attachments;
using Nx.UI.ViewModels.Workspace.Timeline.FriendInvites;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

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
        messages = WithPresentSender(room, messages);
        Dictionary<Guid, ChatMessageItem> byId = new(messages.Count);
        DateTime[] localDates = new DateTime[messages.Count];
        for (int k = 0; k < messages.Count; k++)
        {
            byId[messages[k].MessageId] = messages[k];
            localDates[k] = messages[k].CreatedAtUtc.ToLocalTime().Date;
        }

        ReactionPalette? reactionPalette = ReactionBarBuilder.PaletteOf(room);
        bool isInternalRoom = room.Section == WorkspaceSection.InternalChat;
        string directoryNames = isInternalRoom ? string.Empty : string.Join('\n', context.MentionDirectory.Values);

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
            string start = loc.HistoryStart;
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

            // Above the first message that can be unread: in a customer conversation only the customer's.
            if (!unreadInserted && room.UnreadCount > 0 && msg.RoomSeq > room.LastReadSeq
                && (room.Section == WorkspaceSection.Omnichannel ? msg.IsFromCustomer : !msg.IsMine))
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

            // A received friend request is a line and a card of its own, and belongs to no group of bubbles.
            if (msg.FriendInvite is { } invite && !msg.IsRecalled)
            {
                entries.Add(FriendInviteProjector.Row(room, msg, invite, ConversationPicture(room, context), context, previousRows.GetValueOrDefault(msg.MessageId)));
                continue;
            }

            bool isPlaceholder = MessageBodyDisplay.IsPlaceholder(msg.Body, room.ExternalChannel);
            string shownBody = MessageBodyDisplay.Resolve(msg.Body, room.ExternalChannel, loc);

            bool isContinuation = false;
            if (i > 0 && !gapAbove[i])
            {
                ChatMessageItem prev = messages[i - 1];
                isContinuation = !prev.IsSystem
                    && prev.FriendInvite is null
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
                    || next.FriendInvite is not null
                    || next.SenderId != msg.SenderId
                    || next.IsInternalNote != msg.IsInternalNote
                    || localDates[i + 1] != msgLocalDate
                    || (next.CreatedAtUtc - msg.CreatedAtUtc).TotalMinutes > 5.0;
            }

            bool isOwnSide = msg.IsOnOwnSide(room.Section);
            bool hasAvatarColumn = !isOwnSide && !msg.IsInternalNote;
            bool showAvatar = hasAvatarColumn && isLastInGroup;
            bool isStarred = context.StarredMessageIds.Contains(msg.MessageId);
            MessageQuote? quoteCard = null;
            if (msg.QuoteReply is { } quote)
            {
                string quoteAuthor = quote.AuthorName;
                bool onScreen = byId.TryGetValue(quote.TargetMessageId, out ChatMessageItem? target);
                // A customer conversation has no history to ask around, so only a message on screen can be jumped to.
                bool canJump = onScreen || (room.Section != WorkspaceSection.Omnichannel && room.ExternalChannel is null);
                // Empty once the quoted message left this member's view: the stored text went with it.
                string quoteSnippet = quote.Snippet.Length > 0 ? quote.Snippet : loc.Get(canJump ? nameof(LocalizationService.QuoteOriginalSnippetFallback) : nameof(LocalizationService.QuoteOriginalNotLoaded));
                if (target is not null)
                {
                    quoteAuthor = target.SenderName;
                    string targetBody = MessageBodyDisplay.Resolve(target.Body, room.ExternalChannel, loc);
                    quoteSnippet = target.IsRecalled
                        ? labels.RecalledShort
                        : target.RemovedFile != RemovedFileKind.None && targetBody.Length == 0
                        ? target.RemovedFile == RemovedFileKind.Picture ? labels.PictureRemoved : labels.FileRemoved
                        : (targetBody.Length > QuoteSnippetMaxLength
                            ? string.Concat(targetBody.AsSpan(0, QuoteSnippetMaxLength), "…")
                            : targetBody);
                }

                quoteCard = new MessageQuote(quote.TargetMessageId, quoteAuthor, quoteSnippet, canJump);
            }

            // The failure line says what the pill would; a row that has the line keeps its footer tick instead.
            string failureText = DeliveryStateText.Reason(msg, labels);
            bool isLatestOwn = msg.MessageId == lastOutgoingMessageId;
            bool hasPill = isLatestOwn && failureText.Length == 0;
            string pillText = hasPill ? context.SeenByLabelOf(msg.MessageId) ?? DeliveryStateText.Label(msg, labels) : string.Empty;
            // A poll is only looked at when nobody can be asked: kept, overseen or offline.
            bool pollReachable = msg.Poll is not null && !msg.IsKept && !MessageActionPolicy.IsReadOnly(room) && context.IsOnline;
            bool pollClosed = msg.Poll?.IsClosedAt(context.NowUtc) == true || msg.ChannelPoll?.IsClosedAt(context.NowUtc) == true;
            bool canVote = pollReachable && !room.IsClosed && !pollClosed;
            bool canClosePoll = canVote
                && (msg.IsMine
                    || (room.Kind != ConversationKind.Direct
                        && (context.IsOrganizationAdmin || room.MyRole is RoomMemberRole.Moderator or RoomMemberRole.Owner)));
            MessageEntryViewModel? held = previousRows.GetValueOrDefault(msg.MessageId) as MessageEntryViewModel;
            BodyTokensKey? tokensKey = msg.IsRecalled || isPlaceholder || string.IsNullOrEmpty(msg.Body)
                ? null
                : new BodyTokensKey(
                    msg.Body,
                    isInternalRoom ? string.Join('\n', MentionSpanResolver.NamesOf(msg, context.MentionDirectory)) : directoryNames,
                    msg.MentionAll,
                    isInternalRoom);
            // A body is read again only when it, or a name it can mention, changed.
            IReadOnlyList<MessageTextSpan> spans = tokensKey is not { } key
                ? []
                : held?.TokensKey == key ? held.Model.Content.BodySpans : MentionSpanResolver.Tokenize(key);
            MessageRowModel model = new(
                msg,
                new MessageHeader(
                    VietnameseTextFolder.ExtractInitials(msg.SenderName),
                    !msg.IsMine && !isContinuation && (isChannelOrOmni || msg.IsInternalNote),
                    showAvatar,
                    hasAvatarColumn && !isLastInGroup,
                    room.HighlightAdminMessages && context.AdminSenderIds.Contains(msg.SenderId),
                    showAvatar ? PictureOf(room, msg, context) : null,
                    isOwnSide,
                    TargetOf(room, msg)),
                quoteCard,
                new MessageDelivery(
                    MapDeliveryTick(msg),
                    msg.IsMine ? DeliveryStateText.Label(msg, labels) : string.Empty,
                    hasPill && pillText.Length > 0,
                    pillText,
                    failureText),
                new MessageContent(
                    shownBody,
                    isPlaceholder,
                    spans,
                    isStarred,
                    isLastInGroup || msg.IsEdited || msg.IsPinned || isStarred || (isLatestOwn && !hasPill)),
                new MessageRowRights(
                    room.RoomId,
                    !msg.IsKept && MessageActionPolicy.CanEdit(room, msg),
                    !msg.IsKept && MessageActionPolicy.CanRecall(room, msg, context.NowUtc, context.RecallAuthority),
                    !msg.IsKept && ReactionBarBuilder.OffersPicker(room, msg),
                    !room.IsExternalSendUnavailable && GroupConversationPolicy.AllowsReaction(room),
                    room.BlocksSharing,
                    MessageActionPolicy.IsReadOnly(room),
                    reactionPalette,
                    MessageActionPolicy.CanReply(room, msg, context.IsComposingNote),
                    canVote,
                    pollReachable,
                    canClosePoll,
                    pollClosed,
                    msg.ChannelPoll is not null && !msg.IsKept && !MessageActionPolicy.IsReadOnly(room) && context.IsOnline && context.CanReadChannelPolls,
                    msg.ChannelPoll is null ? string.Empty : loc.Get(ChannelPresentationTable.For(room.ExternalChannel).NameKey),
                    CanActOnChannelPoll(room, msg, context),
                    CanActOnChannelPoll(room, msg, context)
                        && msg.ChannelPoll!.IsOwn
                        && (msg.ChannelPoll.CreatedByMemberId == context.MemberId || context.RecallAuthority.CanAssign),
                    NameOf(context, msg.ChannelPoll?.LastVoteMemberId),
                    NameOf(context, msg.ChannelPoll?.CreatedByMemberId),
                    MessageActionPolicy.CanForward(room, msg.Attachment is not null),
                    CanActOnChannelPoll(room, msg, context)
                        && room.ExternalChannel is { } pollKind
                        && ChannelCapabilitiesTable.For(pollKind).PollManagement),
                labels);

            MessageEntryViewModel row = Row(model, context, held);
            row.TokensKey = tokensKey;
            entries.Add(row);
        }

        return entries;
    }

    // As the server decides it: the account's voice in the group belongs to whoever may answer there.
    private static bool CanActOnChannelPoll(ConversationRoomItem room, ChatMessageItem msg, TimelineProjectionContext context)
        => msg.ChannelPoll is not null
            && !msg.IsKept
            && !msg.IsRecalled
            && context is { IsOnline: true, CanActOnChannelPolls: true, IsComposingNote: false }
            && room is { ExternalChannel: not null, IsExternalSendUnavailable: false }
            && !MessageActionPolicy.IsReadOnly(room)
            && GroupConversationPolicy.AllowsPoll(room)
            && context.RecallAuthority.CanHandle
            && (context.RecallAuthority.CanAssign || room.AssigneeMemberIds.Contains(context.MemberId));

    private static string NameOf(TimelineProjectionContext context, Guid? memberId)
        => memberId is { } id && id != Guid.Empty ? context.ChannelPollMemberName?.Invoke(id) ?? string.Empty : string.Empty;

    /// <summary>
    /// The message as its row shows it: a direct customer is named and coloured as the conversation is now, not as it
    /// was when the row was mapped.
    /// </summary>
    internal static ChatMessageItem AsShown(ConversationRoomItem room, ChatMessageItem msg)
        => room.Section == WorkspaceSection.Omnichannel && !room.IsGroup && msg.IsFromCustomer
            && (msg.SenderName != room.Title || msg.SenderColorIndex != room.AvatarColorIndex)
                ? msg with { SenderName = room.Title, SenderColorIndex = room.AvatarColorIndex }
                : msg;

    private static IReadOnlyList<ChatMessageItem> WithPresentSender(ConversationRoomItem room, IReadOnlyList<ChatMessageItem> messages)
    {
        if (room.Section != WorkspaceSection.Omnichannel || room.IsGroup)
        {
            return messages;
        }

        ChatMessageItem[] shown = new ChatMessageItem[messages.Count];
        for (int i = 0; i < shown.Length; i++)
        {
            shown[i] = AsShown(room, messages[i]);
        }

        return shown;
    }

    private static byte[]? PictureOf(ConversationRoomItem room, ChatMessageItem msg, TimelineProjectionContext context)
    {
        Guid objectId;
        if (room.Section == WorkspaceSection.Omnichannel)
        {
            objectId = msg.IsFromCustomer && !room.IsGroup ? room.AvatarObjectId : Guid.Empty;
        }
        else if (!context.MemberPictureIds.TryGetValue(msg.SenderId, out objectId))
        {
            objectId = room.Kind == ConversationKind.Direct && msg.SenderId == room.PeerMemberId ? room.AvatarObjectId : Guid.Empty;
        }

        return objectId == Guid.Empty ? null : context.PictureOf(objectId);
    }

    private static byte[]? ConversationPicture(ConversationRoomItem room, TimelineProjectionContext context)
        => context.RoomAvatarBytes ?? (room.AvatarObjectId == Guid.Empty ? null : context.PictureOf(room.AvatarObjectId));

    private static SenderTarget TargetOf(ConversationRoomItem room, ChatMessageItem msg)
        => room.Section == WorkspaceSection.Omnichannel && msg.IsFromCustomer
            ? room.IsGroup ? SenderTarget.None : SenderTarget.CustomerDetails
            : SenderTarget.Member;

    private static HistoryGapEntryViewModel Gap(
        State.SeqGap gap,
        Guid above,
        Guid below,
        ConversationRoomItem room,
        TimelineProjectionContext context,
        Dictionary<object, TimelineEntryViewModel> previousRows)
    {
        (string, int) key = ("gap", gap.Id);
        string action = context.Loc.HistoryGapLoad;
        HistoryGapEntryViewModel entry = previousRows.GetValueOrDefault(key) is HistoryGapEntryViewModel held && held.ActionText == action
            ? held
            : new HistoryGapEntryViewModel(gap.Id, context.Loc.HistoryGapRowName, action, context.Loc.HistoryLoading, context.Loc.HistoryFailed, room is { IsOverseeReadOnly: false, ExternalChannel: null }, context.LoadGap) { RowKey = key };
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
        string invite = loc.WelcomeCardInvitePrompt;
        if (previousRows.GetValueOrDefault(WelcomeKey) is GroupWelcomeEntryViewModel welcome
            && welcome.Title == room.Title
            && welcome.ColorIndex == room.AvatarColorIndex
            && welcome.InvitePrompt == invite
            && (welcome.InviteCommand is null) == (context.OpenInviteMembers is null))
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
            loc.WelcomeCardMentionPrompt,
            loc.WelcomeCardReplyPrompt,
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

            if (attachment.ImageBytes is not null)
            {
                card.IsPictureFailed = false;
            }

            card.IsAttachmentPreviewLoaded = context.AutoPreloadMedia || context.ManuallyLoadedAttachments.Contains(msg.MessageId);
            card.LocalSavedPath = context.SavedPathOf(msg.MessageId);
        }

        MessageEntryViewModel row = previous is not null && ReferenceEquals(previous.Card, card) && previous.Model.IsSameRow(model)
            ? previous
            : new MessageEntryViewModel(model, card, context.Actions);
        row.IsHighlighted = msg.MessageId == context.HighlightedMessageId;
        return row;
    }

    private static DeliveryTickKind MapDeliveryTick(ChatMessageItem msg)
        => msg.IsMine
            ? msg.DeliveryState switch
            {
                MessageDeliveryState.Sent when msg.IsAwaitingPlatform => DeliveryTickKind.Waiting,
                MessageDeliveryState.Sent => DeliveryTickKind.Sent,
                MessageDeliveryState.Seen => DeliveryTickKind.Delivered,
                MessageDeliveryState.Failed => DeliveryTickKind.Alert,
                MessageDeliveryState.PartiallySent => DeliveryTickKind.Alert,
                MessageDeliveryState.NotConfirmed => DeliveryTickKind.Alert,
                MessageDeliveryState.Sending => DeliveryTickKind.None,
                _ => DeliveryTickKind.Sent,
            }
            : DeliveryTickKind.None;
}
