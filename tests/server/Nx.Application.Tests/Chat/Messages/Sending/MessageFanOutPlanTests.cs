// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Sending;

/// <summary>Who a new message mentions and notifies (<see cref="MessageFanOutPlan"/>), without a database.</summary>
public sealed class MessageFanOutPlanTests
{
    private static readonly DateTimeOffset s_now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_Sender_IsNeverNotified()
    {
        RoomMemberRecord sender = Member(NotifyLevel.All);
        RoomMemberRecord other = Member(NotifyLevel.All);

        MessageFanOutPlan plan = Create([sender, other], sender.MemberId, [sender.MemberId], mentionAll: true, replyTarget: sender.MemberId);

        Assert.Equal([other.MemberId], plan.Recipients.Select(r => r.MemberId));
    }

    [Fact]
    public void Create_ActiveMute_IsSkipped_AndExpiredMuteIsNotified()
    {
        RoomMemberRecord sender = Member();
        RoomMemberRecord muted = Member(NotifyLevel.All, s_now.AddSeconds(1));
        RoomMemberRecord expired = Member(NotifyLevel.All, s_now.AddSeconds(-1));
        RoomMemberRecord endingNow = Member(NotifyLevel.All, s_now);

        MessageFanOutPlan plan = Create([sender, muted, expired, endingNow], sender.MemberId, [muted.MemberId]);

        Assert.Equal([expired.MemberId, endingNow.MemberId], plan.Recipients.Select(r => r.MemberId));
        Assert.Equal([muted.MemberId], plan.AppliedMentions);
    }

    [Fact]
    public void Create_DropsDuplicateForeignAndSelfMentions_AndKeepsRequestedOrder()
    {
        RoomMemberRecord sender = Member();
        RoomMemberRecord first = Member();
        RoomMemberRecord second = Member();
        MemberId foreign = MemberId.NewVersion7();

        MessageFanOutPlan plan = Create(
            [sender, first, second],
            sender.MemberId,
            [second.MemberId, foreign, sender.MemberId, first.MemberId, second.MemberId]);

        Assert.Equal([second.MemberId, first.MemberId], plan.AppliedMentions);
        Assert.Equal(
            [(first.MemberId, NotificationReason.DirectMention), (second.MemberId, NotificationReason.DirectMention)],
            plan.Recipients);
    }

    [Fact]
    public void Create_MentionAll_NotifiesMembersWithoutAddingAppliedMentions()
    {
        RoomMemberRecord sender = Member();
        RoomMemberRecord defaults = Member();
        RoomMemberRecord none = Member(NotifyLevel.None);

        MessageFanOutPlan plan = Create([sender, defaults, none], sender.MemberId, [], mentionAll: true);

        Assert.Empty(plan.AppliedMentions);
        Assert.Equal([(defaults.MemberId, NotificationReason.MentionAll)], plan.Recipients);
    }

    [Fact]
    public void Create_ReplyTarget_GetsQuoteReply()
    {
        RoomMemberRecord sender = Member();
        RoomMemberRecord target = Member();
        RoomMemberRecord bystander = Member();

        MessageFanOutPlan plan = Create([sender, target, bystander], sender.MemberId, [], replyTarget: target.MemberId);

        Assert.Equal([(target.MemberId, NotificationReason.QuoteReply)], plan.Recipients);
    }

    [Fact]
    public void Create_EmptyRoom_HasNoMentionsOrRecipients()
    {
        MessageFanOutPlan plan = Create([], MemberId.NewVersion7(), [MemberId.NewVersion7()], mentionAll: true);

        Assert.Empty(plan.AppliedMentions);
        Assert.Empty(plan.Recipients);
    }

    private static MessageFanOutPlan Create(
        RoomMemberRecord[] members,
        MemberId sender,
        MemberId[] mentions,
        bool mentionAll = false,
        MemberId? replyTarget = null)
        => MessageFanOutPlan.Create(members, sender, mentions, mentionAll, replyTarget, RoomKind.PublicChannel, s_now);

    private static RoomMemberRecord Member(NotifyLevel level = NotifyLevel.Default, DateTimeOffset? mutedUntil = null)
        => new()
        {
            OrganizationId = OrganizationId.NewVersion7(),
            RoomId = RoomId.NewVersion7(),
            MemberId = MemberId.NewVersion7(),
            NotifyLevel = level,
            MutedUntil = mutedUntil,
        };
}
