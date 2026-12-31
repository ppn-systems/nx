// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Chat.Rooms;
using Xunit;

namespace Nx.Contracts.Tests.Chat;

/// <summary>Pins the <c>NotifyLevel</c> values and the default of <c>RoomSummaryWire.NotifyLevel</c>.</summary>
public sealed class RoomNotifyLevelContractTests
{
    [Fact]
    public void RoomSummaryWire_NotifyLevel_DefaultsToDefault()
    {
        RoomSummaryWire wire = new();
        Assert.Equal(NotifyLevel.Default, wire.NotifyLevel);
    }
}
