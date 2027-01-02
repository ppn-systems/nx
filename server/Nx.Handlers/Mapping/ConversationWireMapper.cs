// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Polls;

namespace Nx.Handlers.Mapping;

/// <summary>
/// Maps conversations, messages, polls and friend invites between the domain and the wire. The provider's poll and
/// option ids and the request behind an invite stay on the server.
/// </summary>
internal static class ConversationWireMapper
{
    public static SendChannelMessageCommand ToSendChannelMessageCommand(Nx.Contracts.Omnichannel.Messages.C2S.SendChannelMessage packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        Nx.Contracts.Omnichannel.Messages.ChannelMentionWire[]? wire = packet.Mentions;
        List<ChannelMention> mentions = new(wire?.Length ?? 0);
        if (wire is not null)
        {
            foreach (Nx.Contracts.Omnichannel.Messages.ChannelMentionWire mention in wire)
            {
                if (mention is not null)
                {
                    mentions.Add(new ChannelMention(mention.ProviderUserId ?? string.Empty, mention.Offset, mention.Length));
                }
            }
        }

        return new SendChannelMessageCommand(packet.ConversationId, packet.ClientMessageId, packet.Body, packet.AttachmentObjectId, packet.QuotedMessageId, mentions);
    }

    public static ChannelMessageWire ToWire(ChannelMessageRecord message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new ChannelMessageWire
        {
            MessageId = message.Id,
            ConversationId = message.ConversationId,
            Seq = message.Seq,
            Direction = message.Direction,
            SenderMemberId = message.SenderMemberId ?? Guid.Empty,
            ClientMessageId = message.ClientMessageId ?? Guid.Empty,
            Body = message.Body,
            AttachmentObjectId = message.AttachmentObjectId ?? Guid.Empty,
            AttachmentFileName = message.AttachmentFileName,
            AttachmentContentType = message.AttachmentContentType,
            AttachmentSizeBytes = message.AttachmentSizeBytes,
            DeliveryState = message.DeliveryState,
            CreatedAtUnixMs = message.CreatedAt.ToUnixTimeMilliseconds(),
            QuotedMessageId = message.QuotedMessageId ?? Guid.Empty,
            IsRecalled = message.RecalledAt is not null,
            CustomerReaction = message.CustomerReaction,
            AgentReaction = message.AgentReaction,
            SenderProviderUserId = message.SenderProviderUserId,
            SenderDisplayName = message.SenderDisplayName,
            ModSeq = message.ModSeq,
            FailureReason = message.FailureReason,
            Poll = ToPollWire(message.RecalledAt is null ? message.Poll : null),
            FriendInvite = ToInviteWire(message.FriendInvite),
            RemovedFile = message.RecalledAt is null ? message.RemovedFile : RemovedFileKind.None,
        };
    }

    // The request that answers the card stays on the server.
    public static ChannelFriendInviteWire ToInviteWire(ChannelFriendInviteRecord? invite)
        => invite is null
            ? new ChannelFriendInviteWire()
            : new ChannelFriendInviteWire
            {
                HasInvite = true,
                State = invite.State,
                Note = invite.Note,
                RequestedAtUnixMs = invite.RequestedAt.ToUnixTimeMilliseconds(),
                ClosedAtUnixMs = invite.ClosedAt?.ToUnixTimeMilliseconds() ?? 0,
            };

    // The provider's poll and option ids stay on the server.
    public static ChannelPollWire ToPollWire(ChannelPollRecord? poll)
    {
        if (poll is null)
        {
            return new ChannelPollWire();
        }

        return new ChannelPollWire
        {
            HasPoll = true,
            Options = [.. poll.OptionTexts],
            Counts = [.. poll.OptionCounts],
            Chosen = [.. poll.OptionChosen],
            OptionsCut = poll.OptionsCut,
            Multiple = poll.IsMultiple,
            Anonymous = poll.IsAnonymous,
            ResultHidden = poll.IsResultHidden,
            IsOwn = poll.IsOwn,
            IsClosed = poll.IsClosed,
            IsOutdated = poll.IsOutdated,
            ClosesAtUnixMs = poll.ClosesAt?.ToUnixTimeMilliseconds() ?? 0,
            RefreshedAtUnixMs = poll.RefreshedAt?.ToUnixTimeMilliseconds() ?? 0,
            Version = poll.Version,
            CreatedByMemberId = poll.CreatedByMemberId ?? Guid.Empty,
            LastVoteMemberId = poll.LastVoteMemberId ?? Guid.Empty,
            LastVoteAtUnixMs = poll.LastVoteAt?.ToUnixTimeMilliseconds() ?? 0,
        };
    }

    public static ChannelMessageWire[] ToWire(IReadOnlyList<ChannelMessageRecord> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ChannelMessageWire[] result = new ChannelMessageWire[messages.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(messages[i]);
        }

        return result;
    }

    /// <summary>The summary on the wire, or an empty one for a refusal.</summary>
    public static ConversationWire ToWireOrEmpty(ConversationSummary? summary) => summary is null ? new ConversationWire() : ToWire(summary);

    /// <summary>Maps one conversation summary.</summary>
    public static ConversationWire ToWire(ConversationSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ConversationRecord c = summary.Conversation;
        Guid[] assignees = new Guid[c.AssigneeMemberIds.Count];
        for (int i = 0; i < assignees.Length; i++)
        {
            assignees[i] = c.AssigneeMemberIds[i];
        }

        Guid[] tagIds = new Guid[summary.TagIds.Count];
        for (int i = 0; i < tagIds.Length; i++)
        {
            tagIds[i] = summary.TagIds[i];
        }

        DateTimeOffset? replyDeadline = ReplyWindowPolicy.Deadline(ChannelCapabilitiesTable.For(summary.ChannelKind), c.LastInboundAt);

        return new ConversationWire
        {
            ConversationId = c.Id,
            ChannelAccountId = c.ChannelAccountId,
            Channel = summary.ChannelKind,
            ContactId = c.ContactId,
            ContactDisplayName = summary.ContactDisplayName,
            ContactAvatarObjectId = summary.ContactAvatarObjectId ?? Guid.Empty,
            State = c.State,
            LastSeq = c.LastSeq,
            LastModSeq = c.LastModSeq,
            LastReadSeq = summary.LastReadSeq,
            UnreadCount = summary.UnreadCount,
            LastMessageAtUnixMs = c.LastMessageAt?.ToUnixTimeMilliseconds() ?? 0,
            LastMessagePreview = summary.LastMessagePreview,
            AssigneeMemberIds = assignees,
            OpenDealStageId = summary.OpenDealStageId ?? Guid.Empty,
            TagIds = tagIds,
            Kind = c.Kind,
            GroupMemberCount = c.GroupMemberCount,
            Pinned = summary.Marker.Pinned,
            MutedUntilUnixMs = summary.Marker.MutedUntilUnixMs,
            ManualUnread = summary.Marker.ManualUnread,
            // 0 means "no window" on the wire, so the "never written" deadline (the epoch) travels as 1.
            ReplyDeadlineAtUnixMs = replyDeadline is DateTimeOffset deadline ? Math.Max(1, deadline.ToUnixTimeMilliseconds()) : 0,
            FollowUpDueAtUnixMs = summary.FollowUpDueAt?.ToUnixTimeMilliseconds() ?? 0,
            IsStranger = summary.IsStranger,
        };
    }

    public static ConversationWire[] ToWire(IReadOnlyList<ConversationSummary> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ConversationWire[] result = new ConversationWire[rows.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(rows[i]);
        }

        return result;
    }

    /// <summary>Copies ids that outlive the packet they arrived in.</summary>
    public static Guid[] CopyIds(Guid[]? ids) => [.. ids ?? []];

    /// <summary>
    /// Maps a conversation for an organization-wide push. Per-member read state (<c>LastReadSeq</c>, <c>UnreadCount</c>)
    /// is not known for a group event and is always sent as <c>0</c>; clients must merge group pushes without touching
    /// their own read fields, which are authoritative only from <c>SyncConversations</c> and their own mark-read.
    /// </summary>
    public static ConversationWire ToGroupEventWire(ConversationSummary summary)
    {
        ConversationWire wire = ToWire(summary);
        wire.LastReadSeq = 0;
        wire.UnreadCount = 0;
        return wire;
    }
}
