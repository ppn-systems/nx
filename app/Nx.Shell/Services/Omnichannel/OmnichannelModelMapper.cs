// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Workspace;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>
/// Maps omnichannel socket snapshots to UI models.
/// </summary>
internal static class OmnichannelModelMapper
{
    /// <summary>Maps a conversation snapshot to a UI room item.</summary>
    public static ConversationRoomItem MapConversation(
        ConversationSnapshot s,
        IReadOnlyDictionary<Guid, string> memberNames,
        LocalizationService loc,
        bool sendUnavailable)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(memberNames);
        ArgumentNullException.ThrowIfNull(loc);

        bool isGroup = s.Kind == ChannelConversationKind.Group;
        string title;
        if (!string.IsNullOrWhiteSpace(s.ContactDisplayName))
        {
            title = s.ContactDisplayName;
        }
        else if (isGroup)
        {
            title = loc.Get("GroupConversationFallbackTitle");
        }
        else
        {
            title = loc.Format("FallbackMemberNameFormat", s.ContactId.ToString("N")[..6]);
        }

        List<string> names = new(s.AssigneeMemberIds.Count);
        for (int i = 0; i < s.AssigneeMemberIds.Count; i++)
        {
            if (memberNames.TryGetValue(s.AssigneeMemberIds[i], out string? name))
            {
                names.Add(name);
            }
        }

        return new ConversationRoomItem
        {
            RoomId = s.ConversationId,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = s.Channel,
            Title = title,
            ContactName = s.ContactDisplayName,
            AvatarColorIndex = AvatarPalette.FromId(s.ConversationId),
            AvatarObjectId = s.ContactAvatarObjectId,
            ChannelContactId = s.ContactId,
            ChannelAccountId = s.ChannelAccountId,
            IsExternalSendUnavailable = sendUnavailable,
            IsCustomerStranger = s.IsStranger,
            IsGroup = isGroup,
            GroupMemberCount = s.GroupMemberCount,
            LastSeq = s.LastSeq,
            LastReadSeq = s.LastReadSeq,
            UnreadCount = s.UnreadCount,
            LastMessagePreview = MessageBodyDisplay.Resolve(s.LastMessagePreview, s.Channel, loc),
            LastActivityAtUtc = s.LastMessageAtUnixMs > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(s.LastMessageAtUnixMs)
                : default,
            ChannelTagIds = [.. s.TagIds],
            AssigneeMemberIds = [.. s.AssigneeMemberIds],
            AssigneeName = names.Count == 0 ? string.Empty : string.Join(", ", names),
            IsPinned = s.Pinned,
            MutedUntilUtc = MuteTimestampCodec.FromWireUnixMs(s.MutedUntilUnixMs),
            IsMuted = s.MutedUntilUnixMs != 0,
            IsMarkedUnread = s.ManualUnread,
            OpenDealStageId = s.OpenDealStageId,
            TaskDueUtc = s.FollowUpDueAtUnixMs > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(s.FollowUpDueAtUnixMs)
                : null,
            ReplyDeadlineUtc = s.ReplyDeadlineAtUnixMs > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(s.ReplyDeadlineAtUnixMs)
                : null,
        };
    }

    /// <summary>Whether the customer wrote the message.</summary>
    public static bool IsFromCustomer(ChannelMessageSnapshot m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return m.Direction == MessageDirection.Inbound;
    }

    /// <summary>Maps a message snapshot to a UI message item.</summary>
    public static ChatMessageItem MapMessage(
        ChannelMessageSnapshot m,
        ConversationRoomItem room,
        Guid selfMemberId,
        string selfDisplayName,
        IReadOnlyDictionary<Guid, string> memberNames,
        LocalizationService? loc = null)
    {
        ArgumentNullException.ThrowIfNull(m);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(memberNames);

        bool inbound = IsFromCustomer(m);
        bool isMine = !inbound && m.SenderMemberId == selfMemberId;
        Guid senderId = inbound ? room.ChannelContactId : m.SenderMemberId;
        string senderName;
        if (inbound && room.IsGroup)
        {
            senderName = string.IsNullOrWhiteSpace(m.SenderDisplayName)
                ? loc?.Get("GroupSenderFallbackName") ?? string.Empty
                : m.SenderDisplayName;
            Guid groupSenderId = GroupSenderIdentity.ToSenderId(m.SenderProviderUserId);
            if (groupSenderId != Guid.Empty)
            {
                senderId = groupSenderId;
            }
        }
        else if (inbound)
        {
            senderName = room.Title;
        }
        else if (isMine)
        {
            senderName = selfDisplayName;
        }
        else if (m.SenderMemberId == Guid.Empty && m.Direction == MessageDirection.Outbound)
        {
            // Typed in the provider's own app, so no member stands behind it.
            senderName = loc?.Get("SenderPhoneOrOtherApp") ?? string.Empty;
        }
        else
        {
            senderName = memberNames.TryGetValue(m.SenderMemberId, out string? name) ? name : string.Empty;
        }

        return new ChatMessageItem
        {
            MessageId = m.MessageId,
            RoomId = m.ConversationId,
            RoomSeq = m.Seq,
            ChangeSeq = m.ModSeq,
            ClientMessageId = m.ClientMessageId,
            SenderId = senderId,
            SenderName = senderName,
            SenderColorIndex = AvatarPalette.FromId(senderId),
            IsMine = isMine,
            IsFromCustomer = inbound,
            IsInternalNote = m.Direction == MessageDirection.InternalNote,
            IsAgentSent = !inbound && m.Direction != MessageDirection.InternalNote && m.SenderMemberId != Guid.Empty,
            Body = m.IsRecalled ? string.Empty : m.Body,
            IsRecalled = m.IsRecalled,
            ChannelPoll = m.IsRecalled || m.Poll is null ? null : ChannelPollSessionService.Map(m.Poll),
            FriendInvite = m.IsRecalled || m.FriendInvite is null ? null : ChannelFriendInviteSessionService.Map(m.FriendInvite),
            QuoteReply = m.QuotedMessageId == Guid.Empty
                ? null
                : new QuoteReplyPreview(m.QuotedMessageId, loc?.Get("QuoteOriginalAuthorFallback") ?? string.Empty, string.Empty),
            RemovedFile = m.IsRecalled ? RemovedFileKind.None : m.RemovedFile,
            RemovedFileObjectId = m.IsRecalled || m.RemovedFile == RemovedFileKind.None ? Guid.Empty : m.AttachmentObjectId,
            Attachment = m.AttachmentObjectId == Guid.Empty || m.IsRecalled || m.RemovedFile != RemovedFileKind.None
                ? null
                : ChatAttachmentPreview.Create(
                    m.AttachmentObjectId,
                    m.AttachmentFileName,
                    m.AttachmentContentType,
                    m.AttachmentSizeBytes,
                    imageBytes: null,
                    0,
                    0),
            DeliveryState = m.DeliveryState switch
            {
                DeliveryState.Failed => MessageDeliveryState.Failed,
                DeliveryState.PartiallySent => MessageDeliveryState.PartiallySent,
                DeliveryState.None or DeliveryState.Pending or DeliveryState.Sent => MessageDeliveryState.Sent,
                _ => MessageDeliveryState.Sent,
            },
            IsAwaitingPlatform = m.DeliveryState == DeliveryState.Pending && m.Direction == MessageDirection.Outbound,
            FailureReason = MapFailureReason(m),
            CreatedAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(m.CreatedAtUnixMs),
            Reactions = MapReactions(m, ChannelPresentationTable.For(room.ExternalChannel).Reactions),
        };
    }

    // A failed message without a reason this app knows reads as the general text, so it is never None.
    private static MessageFailureReason MapFailureReason(ChannelMessageSnapshot m)
        => m.DeliveryState is not (DeliveryState.Failed or DeliveryState.PartiallySent) || m.Direction != MessageDirection.Outbound
            ? MessageFailureReason.None
            : m.FailureReason switch
            {
                DeliveryFailureReason.ReplyWindowClosed => MessageFailureReason.ReplyWindowClosed,
                DeliveryFailureReason.Throttled => MessageFailureReason.Throttled,
                DeliveryFailureReason.AccountReconnectRequired => MessageFailureReason.AccountReconnectRequired,
                DeliveryFailureReason.RecipientUnreachable => MessageFailureReason.RecipientUnreachable,
                DeliveryFailureReason.AttachmentRefused => MessageFailureReason.AttachmentRefused,
                DeliveryFailureReason.OutcomeUnknown => MessageFailureReason.OutcomeUnknown,
                DeliveryFailureReason.None or DeliveryFailureReason.Other or _ => MessageFailureReason.Other,
            };

    /// <summary>Renders the customer's reaction (not mine) and the agents' reaction (mine) as one chip each.</summary>
    private static IReadOnlyList<ReactionSummaryItem> MapReactions(ChannelMessageSnapshot m, ReactionPalette? palette)
    {
        if (palette is null || m.IsRecalled || m.Direction == MessageDirection.InternalNote)
        {
            return [];
        }

        List<ReactionSummaryItem> chips = [];
        string customer = palette.EmojiOf(m.CustomerReaction);
        if (customer.Length > 0)
        {
            chips.Add(new ReactionSummaryItem(customer, 1, false));
        }

        string agent = palette.EmojiOf(m.AgentReaction);
        if (agent.Length > 0)
        {
            chips.Add(new ReactionSummaryItem(agent, 1, true));
        }

        return chips;
    }
}
