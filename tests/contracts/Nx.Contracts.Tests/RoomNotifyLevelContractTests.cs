// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Chat.Rooms;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>Pins the <c>NotifyLevel</c> values and the default of <c>RoomSummaryWire.NotifyLevel</c>.</summary>
public sealed class RoomNotifyLevelContractTests
{
    [Fact]
    public void NotifyLevel_Values_AreDefault0All1Mentions2None3()
    {
        Assert.Equal((byte)0, (byte)NotifyLevel.Default);
        Assert.Equal((byte)1, (byte)NotifyLevel.All);
        Assert.Equal((byte)2, (byte)NotifyLevel.Mentions);
        Assert.Equal((byte)3, (byte)NotifyLevel.None);
    }

    [Fact]
    public void RoomSummaryWire_NotifyLevel_DefaultsToDefault()
    {
        RoomSummaryWire wire = new();
        Assert.Equal(NotifyLevel.Default, wire.NotifyLevel);
    }
}
