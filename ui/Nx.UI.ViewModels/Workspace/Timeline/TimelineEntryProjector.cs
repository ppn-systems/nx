// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Abstractions;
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

    public static List<TimelineEntryViewModel> Project(
        ConversationRoomItem room,
        IReadOnlyList<ChatMessageItem> messages,
        DateTimeOffset nowUtc,
        LocalizationService loc,
        bool autoPreloadMediaOnSync,
        IReadOnlySet<Guid> manuallyLoadedAttachments,
        Func<Guid, Guid, string, Task> toggleReactionAsync,
        Action<Guid, Guid, string, string> startQuoteReply,
        Action<Guid> jumpToMessage,
        Action<Guid> markAttachmentLoaded,
        IReadOnlySet<Guid>? adminSenderIds = null,
        Func<Guid, bool, Task>? togglePinAsync = null,
        Func<Guid, string, Task>? downloadAttachmentAsync = null,
        Func<Guid, Task>? openSenderProfileAsync = null,
        IReadOnlyDictionary<Guid, string>? mentionDirectory = null,
        IReadOnlySet<Guid>? starredMessageIds = null,
        Action<ChatMessageItem>? openShareModal = null,
        Func<string, Task>? copyMessageTextAsync = null,
        Action<Guid>? toggleStarMessage = null,
        Action<ChatMessageItem>? viewMessageDetails = null,
        Action<Guid>? deleteMessageForMe = null,
        Action<Guid>? openPhotoViewer = null,
        byte[]? roomAvatarBytes = null,
        Action? openInviteMembers = null,
        Func<Guid, Guid, string, byte[]?, Task<string?>>? downloadAttachmentWithPathAsync = null,
        Func<Guid, Guid, string, byte[]?, string?, Task<string?>>? openAttachmentFolderAsync = null,
        Func<Guid, string?>? resolveSavedAttachmentPath = null,
        Func<Guid, bool>? isObjectCachedLocally = null,
        Func<Guid, Task<byte[]?>>? downloadObjectBytes = null,
        IVideoPlaybackService? videoPlayback = null,
        Action<ChatMessageItem>? beginEditMessage = null,
        Action<Guid>? beginRecallMessage = null,
        Func<Guid, string?>? seenByLabelOf = null,
        Func<Guid, Guid, string, byte[]?, string?, Task<string?>>? openAttachmentAsync = null,
        RecallAuthority recallAuthority = default)
    {
        Dictionary<Guid, ChatMessageItem> byId = new(messages.Count);
        DateTime[] localDates = new DateTime[messages.Count];
        for (int k = 0; k < messages.Count; k++)
        {
            byId[messages[k].MessageId] = messages[k];
            localDates[k] = messages[k].CreatedAtUtc.ToLocalTime().Date;
        }

        TimelineLabels labels = TimelineLabels.Create(loc);
        ReactionPalette? reactionPalette = ReactionBarBuilder.PaletteOf(room);
        List<string>? directoryNames = room.Section != WorkspaceSection.InternalChat && mentionDirectory is not null
            ? [.. mentionDirectory.Values]
            : null;

        bool isChannelOrOmni = room.Kind != ConversationKind.Direct;
        List<TimelineEntryViewModel> entries = [];

        Guid lastOutgoingMessageId = Guid.Empty;
        for (int i = messages.Count - 1; i >= 0; i--)
        {
            ChatMessageItem candidate = messages[i];
            if (!candidate.IsSystem && candidate.IsMine && !candidate.IsInternalNote)
            {
                lastOutgoingMessageId = candidate.MessageId;
                break;
            }
        }

        if (room.Kind is ConversationKind.PublicChannel or ConversationKind.PrivateChannel)
        {
            entries.Add(new GroupWelcomeEntryViewModel(
                room.Title,
                VietnameseTextFolder.ExtractInitials(room.Title),
                room.AvatarColorIndex,
                roomAvatarBytes,
                loc.Get("WelcomeCardInvitePrompt"),
                loc.Get("WelcomeCardMentionPrompt"),
                loc.Get("WelcomeCardReplyPrompt"),
                openInviteMembers));
        }

        DateTime? lastDate = null;
        bool unreadInserted = false;

        for (int i = 0; i < messages.Count; i++)
        {
            ChatMessageItem msg = messages[i];
            DateTime msgLocalDate = localDates[i];

            if (lastDate != msgLocalDate)
            {
                lastDate = msgLocalDate;
                entries.Add(new DateSeparatorEntryViewModel(
                    RelativeTimeFormatter.FormatDateHeader(msg.CreatedAtUtc, nowUtc, loc)));
            }

            if (!unreadInserted && room.UnreadCount > 0 && msg.RoomSeq > room.LastReadSeq && !msg.IsMine)
            {
                unreadInserted = true;
                entries.Add(new UnreadDividerEntryViewModel(
                    labels.UnreadDivider));
            }

            if (msg.IsSystem)
            {
                entries.Add(new SystemEventEntryViewModel(
                    msg.Body,
                    RelativeTimeFormatter.FormatClock(msg.CreatedAtUtc)));
                continue;
            }

            bool isPlaceholder = MessageBodyDisplay.IsPlaceholder(msg.Body, room.ExternalChannel);
            string shownBody = MessageBodyDisplay.Resolve(msg.Body, room.ExternalChannel, loc);

            bool isContinuation = false;
            if (i > 0)
            {
                ChatMessageItem prev = messages[i - 1];
                isContinuation = !prev.IsSystem
                    && prev.SenderId == msg.SenderId
                    && prev.IsInternalNote == msg.IsInternalNote
                    && localDates[i - 1] == msgLocalDate
                    && (msg.CreatedAtUtc - prev.CreatedAtUtc).TotalMinutes <= 5.0;
            }

            bool isLastInGroup = true;
            if (i + 1 < messages.Count)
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

            string clock = RelativeTimeFormatter.FormatClock(msg.CreatedAtUtc);
            string deliveryGlyph = FormatDeliveryGlyph(msg);
            DeliveryTickKind deliveryTick = MapDeliveryTick(msg);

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
                    new AsyncRelayCommand(() => toggleReactionAsync(capturedRoomId, capturedMsgId, capturedEmoji), () => !room.IsOverseeReadOnly)));
            }

            bool hasReactionPicker = ReactionBarBuilder.OffersPicker(room, msg);

            string recalledShort = labels.RecalledShort;
            string accessibleSummary = string.Create(
                CultureInfo.InvariantCulture,
                $"{msg.SenderName}, {clock}, {(msg.IsRecalled ? recalledShort : shownBody)}");

            Guid msgIdForActions = msg.MessageId;
            string senderForReply = msg.SenderName;
            string bodyForReply = msg.IsRecalled ? recalledShort : shownBody;
            Guid quoteTarget = msg.QuoteReply?.TargetMessageId ?? Guid.Empty;
            bool isPreviewLoaded = msg.Attachment is not null
                && (autoPreloadMediaOnSync || manuallyLoadedAttachments.Contains(msg.MessageId));

            bool showAdminKey = room.HighlightAdminMessages && adminSenderIds is not null && adminSenderIds.Contains(msg.SenderId);
            Guid capturedAttachmentObjId = msg.Attachment?.ObjectId ?? Guid.Empty;
            string capturedAttachmentFileName = msg.Attachment?.FileName ?? string.Empty;
            byte[]? capturedAttachmentBytes = msg.Attachment?.ImageBytes;
            Guid capturedSenderId = msg.SenderId;
            bool capturedNextPinnedState = !msg.IsPinned;
            bool isStarred = starredMessageIds is not null && starredMessageIds.Contains(msg.MessageId);
            bool showTimestamp = isLastInGroup || msg.IsEdited || msg.IsPinned || isStarred;
            IReadOnlyList<MessageTextSpan> bodySpans = msg.IsRecalled || isPlaceholder || string.IsNullOrEmpty(msg.Body)
                ? []
                : MentionSpanResolver.Tokenize(msg, room, mentionDirectory, directoryNames);
            string? initialLocalPath = msg.Attachment is null ? null : resolveSavedAttachmentPath?.Invoke(msg.MessageId);
            bool hasBottomDeliveryPill = msg.MessageId == lastOutgoingMessageId;
            string bottomDeliveryPillText = hasBottomDeliveryPill ? seenByLabelOf?.Invoke(msg.MessageId) ?? FormatBottomDeliveryLabel(msg, labels) : string.Empty;
            ChatMessageItem capturedMessage = msg;
            string capturedBody = msg.Body;

            bool hasQuote = msg.QuoteReply is not null;
            string quoteAuthor = msg.QuoteReply?.AuthorName ?? string.Empty;
            string quoteSnippet = msg.QuoteReply?.Snippet ?? string.Empty;
            if (msg.QuoteReply is { } quote && byId.TryGetValue(quote.TargetMessageId, out ChatMessageItem? quoteTargetMessage))
            {
                quoteAuthor = quoteTargetMessage.SenderName;
                string quoteTargetBody = MessageBodyDisplay.Resolve(quoteTargetMessage.Body, room.ExternalChannel, loc);
                quoteSnippet = quoteTargetMessage.IsRecalled
                    ? recalledShort
                    : (quoteTargetBody.Length > QuoteSnippetMaxLength
                        ? string.Concat(quoteTargetBody.AsSpan(0, QuoteSnippetMaxLength), "…")
                        : quoteTargetBody);
            }

            bool canEdit = beginEditMessage is not null && MessageActionPolicy.CanEdit(room, msg);
            bool canRecall = beginRecallMessage is not null && MessageActionPolicy.CanRecall(room, msg, nowUtc, recallAuthority);

            MessageEntryViewModel? createdEntry = null;
            IRelayCommand? downloadCmd = msg.Attachment is null
                ? null
                : (downloadAttachmentWithPathAsync is not null
                    ? new AsyncRelayCommand(async () =>
                    {
                        string? savedPath = await downloadAttachmentWithPathAsync(
                            msgIdForActions,
                            capturedAttachmentObjId,
                            capturedAttachmentFileName,
                            capturedAttachmentBytes).ConfigureAwait(true);
                        if (!string.IsNullOrWhiteSpace(savedPath) && createdEntry is not null)
                        {
                            createdEntry.LocalSavedPath = savedPath;
                        }
                    })
                    : (downloadAttachmentAsync is null || capturedAttachmentObjId == Guid.Empty
                        ? null
                        : new AsyncRelayCommand(() => downloadAttachmentAsync(capturedAttachmentObjId, capturedAttachmentFileName))));

            IRelayCommand? openFolderCmd = msg.Attachment is null || openAttachmentFolderAsync is null
                ? null
                : new AsyncRelayCommand(async () =>
                {
                    string? savedPath = await openAttachmentFolderAsync(
                        msgIdForActions,
                        capturedAttachmentObjId,
                        capturedAttachmentFileName,
                        capturedAttachmentBytes,
                        createdEntry?.LocalSavedPath).ConfigureAwait(true);
                    if (!string.IsNullOrWhiteSpace(savedPath) && createdEntry is not null)
                    {
                        createdEntry.LocalSavedPath = savedPath;
                    }
                });

            IRelayCommand? openAttachmentCmd = msg.Attachment is null || openAttachmentAsync is null
                ? null
                : new AsyncRelayCommand(async () =>
                {
                    string? savedPath = await openAttachmentAsync(
                        msgIdForActions,
                        capturedAttachmentObjId,
                        capturedAttachmentFileName,
                        capturedAttachmentBytes,
                        createdEntry?.LocalSavedPath).ConfigureAwait(true);
                    if (!string.IsNullOrWhiteSpace(savedPath) && createdEntry is not null)
                    {
                        createdEntry.LocalSavedPath = savedPath;
                    }
                });

            createdEntry = new MessageEntryViewModel(
                msg.MessageId,
                msg.IsMine,
                msg.IsInternalNote,
                showSenderHeader,
                showAvatar,
                showAvatarSpacer,
                isContinuation,
                msg.SenderName,
                VietnameseTextFolder.ExtractInitials(msg.SenderName),
                msg.SenderColorIndex,
                shownBody,
                msg.IsRecalled,
                labels.RecalledTombstone,
                hasQuote,
                quoteAuthor,
                quoteSnippet,
                reactionVms,
                clock,
                msg.IsEdited,
                labels.EditedLabel,
                deliveryGlyph,
                msg.MentionsMe,
                accessibleSummary,
                labels.QuoteReplyTooltip,
                labels.QuickReactAccessibleName,
                labels.InternalNotePrefix,
                new RelayCommand(() => startQuoteReply(msgIdForActions, capturedSenderId, senderForReply, bodyForReply)),
                new RelayCommand(() => jumpToMessage(quoteTarget)),
                new AsyncRelayCommand<string>(emoji => string.IsNullOrEmpty(emoji)
                    ? Task.CompletedTask
                    : toggleReactionAsync(room.RoomId, msgIdForActions, emoji)),
                msg.Attachment,
                isPreviewLoaded,
                () => markAttachmentLoaded(msgIdForActions),
                msg.IsPinned,
                showAdminKey,
                togglePinAsync is null ? null : new AsyncRelayCommand(() => togglePinAsync(msgIdForActions, capturedNextPinnedState)),
                downloadCmd,
                openSenderProfileAsync is null || msg.IsMine || capturedSenderId == Guid.Empty
                    ? null
                    : new AsyncRelayCommand(() => openSenderProfileAsync(capturedSenderId)),
                bodySpans,
                showTimestamp,
                isStarred,
                labels.ShareTooltip,
                labels.MoreActionsTooltip,
                labels.CopyText,
                msg.IsPinned ? labels.Unpin : labels.Pin,
                isStarred ? labels.Unstar : labels.Star,
                labels.ViewDetails,
                labels.DeleteForMe,
                openShareModal is null ? null : new RelayCommand(() => openShareModal(capturedMessage)),
                copyMessageTextAsync is null || msg.IsRecalled || isPlaceholder || string.IsNullOrWhiteSpace(msg.Body)
                    ? null
                    : new AsyncRelayCommand(() => copyMessageTextAsync(capturedBody)),
                toggleStarMessage is null ? null : new RelayCommand(() => toggleStarMessage(msgIdForActions)),
                viewMessageDetails is null ? null : new RelayCommand(() => viewMessageDetails(capturedMessage)),
                deleteMessageForMe is null ? null : new RelayCommand(() => deleteMessageForMe(msgIdForActions)),
                openPhotoViewer is null || msg.IsRecalled || msg.Attachment is not { IsImage: true }
                    ? null
                    : new RelayCommand(() => openPhotoViewer(msgIdForActions)),
                labels.PhotoViewerOpenTooltip,
                openFolderCmd,
                labels.AttachmentOnCloud,
                labels.AttachmentOnDevice,
                labels.AttachmentOpenFolderTooltip,
                labels.AttachmentDownloadTooltip,
                initialLocalPath,
                hasBottomDeliveryPill,
                bottomDeliveryPillText,
                downloadObjectBytes,
                videoPlayback,
                labels.VideoOpening,
                labels.VideoFailed,
                deliveryTick,
                hasBottomDeliveryPill ? deliveryTick : DeliveryTickKind.None,
                room is { Section: not WorkspaceSection.Omnichannel, IsSharingBlocked: true },
                isPlaceholder)
            {
                IsAttachmentCachedOnDevice = msg.Attachment is { ObjectId: Guid cachedObjectId }
                    && cachedObjectId != Guid.Empty
                    && isObjectCachedLocally?.Invoke(cachedObjectId) == true,
                DeliveryTickAccessibleName = msg.IsMine ? FormatBottomDeliveryLabel(msg, labels) : string.Empty,
                HasReactionPicker = hasReactionPicker,
                IsReactionPickerEnabled = !room.IsExternalSendUnavailable && GroupConversationPolicy.AllowsReaction(room),
                ReactionPickerAccessibleName = labels.ReactionPickerAccessibleName,
                ReactionChoices = hasReactionPicker && reactionPalette is not null ? ReactionBarBuilder.BuildChoices(room.RoomId, msg, reactionPalette, labels.ReactionChoiceNames[reactionPalette], toggleReactionAsync) : [],
                CanEditMessage = canEdit,
                CanRecallMessage = canRecall,
                EditActionLabel = labels.EditAction,
                RecallActionLabel = labels.RecallAction,
                OpenAttachmentCommand = openAttachmentCmd,
                EditMessageCommand = canEdit ? new RelayCommand(() => beginEditMessage!(capturedMessage)) : null,
                RecallMessageCommand = canRecall ? new RelayCommand(() => beginRecallMessage!(msgIdForActions)) : null,
            };

            entries.Add(createdEntry);
        }

        return entries;
    }

    private static string FormatDeliveryGlyph(ChatMessageItem msg)
        => msg.IsMine
            ? msg.DeliveryState switch
            {
                MessageDeliveryState.Sent => "\u2713",
                MessageDeliveryState.Seen => "\u2713\u2713",
                MessageDeliveryState.Failed => "!",
                MessageDeliveryState.PartiallySent => "!",
                _ => "\u2713",
            }
            : string.Empty;

    private static DeliveryTickKind MapDeliveryTick(ChatMessageItem msg)
        => msg.IsMine
            ? msg.DeliveryState switch
            {
                MessageDeliveryState.Sent => DeliveryTickKind.Sent,
                MessageDeliveryState.Seen => DeliveryTickKind.Delivered,
                MessageDeliveryState.Failed => DeliveryTickKind.Alert,
                MessageDeliveryState.PartiallySent => DeliveryTickKind.Alert,
                _ => DeliveryTickKind.Sent,
            }
            : DeliveryTickKind.None;

    private static string FormatBottomDeliveryLabel(ChatMessageItem msg, TimelineLabels labels)
        => msg.DeliveryState switch
        {
            MessageDeliveryState.Seen => labels.DeliverySeen,
            MessageDeliveryState.Sent => labels.DeliverySent,
            MessageDeliveryState.Failed => labels.DeliverySending,
            MessageDeliveryState.PartiallySent => labels.DeliveryPartiallySent,
            _ => labels.DeliverySent,
        };
}
