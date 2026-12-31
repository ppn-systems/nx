// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Notifications;

/// <summary>Pure mention matrix of <see cref="NotificationPolicy.EvaluateReason"/>.</summary>
public sealed class NotificationPolicyMentionTests
{
    public static TheoryData<NotifyLevel, RoomKind> LevelsAndKinds()
    {
        TheoryData<NotifyLevel, RoomKind> data = [];
        foreach (NotifyLevel level in Enum.GetValues<NotifyLevel>())
        {
            foreach (RoomKind kind in Enum.GetValues<RoomKind>())
            {
                data.Add(level, kind);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(LevelsAndKinds))]
    public void DirectMention_NotifyLevelNone_StillReturnsDirectMention(NotifyLevel level, RoomKind kind)
    {
        Assert.Equal(
            NotificationReason.DirectMention,
            NotificationPolicy.EvaluateReason(kind, Recipient(NotifyLevel.None), true, false, false));
        Assert.Equal(
            NotificationReason.DirectMention,
            NotificationPolicy.EvaluateReason(kind, Recipient(level), true, false, false));
    }

    [Theory]
    [MemberData(nameof(LevelsAndKinds))]
    public void DirectMention_BeatsQuoteReplyAndMentionAll(NotifyLevel level, RoomKind kind)
        => Assert.Equal(
            NotificationReason.DirectMention,
            NotificationPolicy.EvaluateReason(kind, Recipient(level), true, true, true));

    [Theory]
    [InlineData(RoomKind.PublicChannel)]
    [InlineData(RoomKind.PrivateChannel)]
    public void MentionAll_NotifyLevelMentions_ReturnsMentionAll(RoomKind kind)
        => Assert.Equal(
            NotificationReason.MentionAll,
            NotificationPolicy.EvaluateReason(kind, Recipient(NotifyLevel.Mentions), false, true, false));

    [Theory]
    [InlineData(RoomKind.PublicChannel)]
    [InlineData(RoomKind.PrivateChannel)]
    public void MentionAll_NotifyLevelNone_ReturnsNull(RoomKind kind)
        => Assert.Null(NotificationPolicy.EvaluateReason(kind, Recipient(NotifyLevel.None), false, true, false));

    [Theory]
    [InlineData(RoomKind.PublicChannel)]
    [InlineData(RoomKind.PrivateChannel)]
    public void ChannelMessageWithoutMention_NotifyLevelMentions_ReturnsNull(RoomKind kind)
        => Assert.Null(NotificationPolicy.EvaluateReason(kind, Recipient(NotifyLevel.Mentions), false, false, false));

    [Fact]
    public void DefaultLevel_PublicChannel_BehavesAsMentions_PrivateChannelAndDirect_BehaveAsAll()
    {
        RoomMemberRecord defaults = Recipient(NotifyLevel.Default);

        Assert.Null(NotificationPolicy.EvaluateReason(RoomKind.PublicChannel, defaults, false, false, false));
        Assert.Equal(NotificationReason.MentionAll, NotificationPolicy.EvaluateReason(RoomKind.PublicChannel, defaults, false, true, false));
        Assert.Equal(NotificationReason.ChannelMessage, NotificationPolicy.EvaluateReason(RoomKind.PrivateChannel, defaults, false, false, false));
        Assert.Equal(NotificationReason.DirectMessage, NotificationPolicy.EvaluateReason(RoomKind.Direct, defaults, false, false, false));
    }

    private static RoomMemberRecord Recipient(NotifyLevel level)
        => new()
        {
            OrganizationId = OrganizationId.NewVersion7(),
            RoomId = RoomId.NewVersion7(),
            MemberId = MemberId.NewVersion7(),
            NotifyLevel = level,
        };
}
