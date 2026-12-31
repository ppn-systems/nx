// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Xunit;

namespace Nx.UI.Tests.Rooms.RoomSettings;

public sealed class RoomMuteStateTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    private static ConversationRoomItem Room(bool isMuted, DateTimeOffset? until) => new()
    {
        RoomId = Guid.NewGuid(),
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PublicChannel,
        Title = "phong",
        IsMuted = isMuted,
        MutedUntilUtc = until,
    };

    [Fact]
    public void IsActive_TimedMuteBeforeExpiry_IsTrue()
        => Assert.True(RoomMuteState.IsActive(Room(true, s_now.AddSeconds(1)), s_now));

    [Fact]
    public void IsActive_TimedMuteAtExactExpiry_IsFalse()
        => Assert.False(RoomMuteState.IsActive(Room(true, s_now), s_now));

    [Fact]
    public void IsActive_IndefiniteMute_IsTrue()
        => Assert.True(RoomMuteState.IsActive(Room(true, DateTimeOffset.MaxValue), s_now.AddDays(400)));

    [Fact]
    public void IsActive_NoTimestampAndLegacyFlagSet_FallsBackToIsMuted()
    {
        Assert.True(RoomMuteState.IsActive(Room(true, null), s_now));
        Assert.False(RoomMuteState.IsActive(Room(false, null), s_now));
    }

    [Fact]
    public void ToWireUnixMs_ExpiredMute_IsZero()
        => Assert.Equal(0L, RoomMuteState.ToWireUnixMs(Room(true, s_now.AddMinutes(-1)), s_now));

    [Fact]
    public void ToWireUnixMs_ActiveTimedMute_IsTheTimestamp()
    {
        DateTimeOffset until = s_now.AddHours(1);
        Assert.Equal(until.ToUnixTimeMilliseconds(), RoomMuteState.ToWireUnixMs(Room(true, until), s_now));
    }

    [Fact]
    public void ToWireUnixMs_IndefiniteMute_IsMinusOne()
        => Assert.Equal(-1L, RoomMuteState.ToWireUnixMs(Room(true, DateTimeOffset.MaxValue), s_now));
}
