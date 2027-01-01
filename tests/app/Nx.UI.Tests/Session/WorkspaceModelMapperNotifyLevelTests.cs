// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Rooms;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Xunit;

namespace Nx.UI.Tests.Session;

public sealed class WorkspaceModelMapperNotifyLevelTests
{
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000f0aa");
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void MapRoomSummary_CarriesNotifyLevel()
    {
        ChatRoomSummarySnapshot summary = new(
            Guid.NewGuid(),
            RoomKind.PublicChannel,
            "kenh",
            string.Empty,
            Guid.Empty,
            1,
            2,
            RoomMemberRole.Member,
            0,
            0,
            0,
            0,
            NotifyLevel: NotifyLevel.Mentions);

        ConversationRoomItem item = WorkspaceModelMapper.MapRoomSummary(summary, Guid.Empty, new LocalizationService(), s_now);

        Assert.Equal(NotifyLevel.Mentions, item.NotifyLevel);
    }

    [Fact]
    public void MapMessage_DirectMention_SetsMentionsMeDirectly()
    {
        ChatMessageItem item = Map(mentionIds: [Guid.NewGuid(), s_me], mentionAll: false);

        Assert.True(item.MentionsMe);
        Assert.True(item.MentionsMeDirectly);
    }

    [Fact]
    public void MapMessage_MentionAllOnly_DoesNotSetMentionsMeDirectly()
    {
        ChatMessageItem item = Map(mentionIds: [], mentionAll: true);

        Assert.True(item.MentionsMe);
        Assert.False(item.MentionsMeDirectly);
    }

    private static ChatMessageItem Map(IReadOnlyList<Guid> mentionIds, bool mentionAll)
        => WorkspaceModelMapper.MapMessage(
            new ChatMessageSnapshot(
                Guid.NewGuid(),
                Guid.NewGuid(),
                1,
                1,
                Guid.NewGuid(),
                Guid.NewGuid(),
                MessageKind.User,
                Guid.Empty,
                "noi dung",
                mentionIds,
                mentionAll,
                s_now.ToUnixTimeMilliseconds(),
                0,
                false),
            s_me,
            "Tôi",
            new LocalizationService());
}
