// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Xunit;

namespace Nx.UI.Tests.Session;

public sealed class WorkspaceModelMapperMuteTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    private static ConversationRoomItem Map(long mutedUntilUnixMs)
        => WorkspaceModelMapper.MapRoomSummary(
            new ChatRoomSummarySnapshot(Guid.NewGuid(), RoomKind.PublicChannel, "kenh", string.Empty, Guid.Empty, 1, 2, RoomMemberRole.Member, 0, 0, 0, 0, MutedUntilUnixMs: mutedUntilUnixMs),
            Guid.Empty,
            new LocalizationService(),
            s_now);

    [Fact]
    public void MapRoomSummary_ExpiredMutedUntil_IsNotMutedButKeepsTimestamp()
    {
        DateTimeOffset past = s_now.AddSeconds(-1);

        ConversationRoomItem item = Map(past.ToUnixTimeMilliseconds());

        Assert.False(item.IsMuted);
        Assert.Equal(past, item.MutedUntilUtc);
    }

    [Fact]
    public void MapRoomSummary_FutureMutedUntil_IsMuted()
        => Assert.True(Map(s_now.AddHours(1).ToUnixTimeMilliseconds()).IsMuted);

    [Fact]
    public void MapRoomSummary_MinusOneSentinel_IsMuted()
        => Assert.True(Map(-1).IsMuted);

    [Fact]
    public void MapRoomSummary_ZeroSentinel_IsNotMuted()
    {
        ConversationRoomItem item = Map(0);

        Assert.False(item.IsMuted);
        Assert.Null(item.MutedUntilUtc);
    }
}
