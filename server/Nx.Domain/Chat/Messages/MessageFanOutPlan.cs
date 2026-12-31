// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat.Messages;

/// <summary>
/// Pure domain decision of who a new room message mentions and who is notified about it, and why.
/// </summary>
public sealed class MessageFanOutPlan
{
    private MessageFanOutPlan(List<MemberId> appliedMentions, List<(MemberId MemberId, NotificationReason Reason)> recipients)
    {
        this.AppliedMentions = appliedMentions;
        this.Recipients = recipients;
    }

    /// <summary>
    /// Requested mentions that apply to the message, in requested order: room members only, without the sender or duplicates.
    /// </summary>
    public IReadOnlyList<MemberId> AppliedMentions { get; }

    /// <summary>Members to notify with the reason, in member list order.</summary>
    public IReadOnlyList<(MemberId MemberId, NotificationReason Reason)> Recipients { get; }

    /// <summary>
    /// Builds the plan. The sender is never notified, members muted past <paramref name="nowUtc"/> are skipped, and
    /// <see cref="NotificationPolicy"/> decides the reason for everyone else.
    /// </summary>
    public static MessageFanOutPlan Create(
        IReadOnlyList<RoomMemberRecord> members,
        MemberId senderId,
        IReadOnlyList<MemberId> requestedMentionIds,
        bool mentionAll,
        MemberId? replyTargetSenderId,
        RoomKind roomKind,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(requestedMentionIds);

        List<MemberId> appliedMentions = [];
        HashSet<MemberId>? mentioned = null;
        if (requestedMentionIds.Count > 0)
        {
            HashSet<MemberId> memberIds = new(members.Count);
            for (int i = 0; i < members.Count; i++)
            {
                _ = memberIds.Add(members[i].MemberId);
            }

            mentioned = [];
            for (int i = 0; i < requestedMentionIds.Count; i++)
            {
                MemberId mentionedId = requestedMentionIds[i];
                if (mentionedId != senderId && memberIds.Contains(mentionedId) && mentioned.Add(mentionedId))
                {
                    appliedMentions.Add(mentionedId);
                }
            }
        }

        List<(MemberId MemberId, NotificationReason Reason)> recipients = new(members.Count);
        for (int i = 0; i < members.Count; i++)
        {
            RoomMemberRecord member = members[i];
            if (member.MemberId == senderId || member.MutedUntil > nowUtc)
            {
                continue;
            }

            NotificationReason? reason = NotificationPolicy.EvaluateReason(
                roomKind,
                member,
                mentioned is not null && mentioned.Contains(member.MemberId),
                mentionAll,
                replyTargetSenderId == member.MemberId);

            if (reason is not null)
            {
                recipients.Add((member.MemberId, reason.Value));
            }
        }

        return new MessageFanOutPlan(appliedMentions, recipients);
    }
}
