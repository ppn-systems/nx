// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Rooms;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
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

    public static TheoryData<long, bool, DateTimeOffset?> MutedUntilCases() => new()
    {
        { s_now.AddSeconds(-1).ToUnixTimeMilliseconds(), false, s_now.AddSeconds(-1) },
        { s_now.AddHours(1).ToUnixTimeMilliseconds(), true, s_now.AddHours(1) },
        { -1, true, DateTimeOffset.MaxValue },
        { 0, false, null },
    };

    [Theory]
    [MemberData(nameof(MutedUntilCases))]
    public void MapRoomSummary_MutedUntil_SetsTheFlagAndKeepsTheTime(long mutedUntilUnixMs, bool muted, DateTimeOffset? until)
    {
        ConversationRoomItem item = Map(mutedUntilUnixMs);

        Assert.Equal(muted, item.IsMuted);
        Assert.Equal(until, item.MutedUntilUtc);
    }
}
