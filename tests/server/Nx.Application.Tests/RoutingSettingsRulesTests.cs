// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Omnichannel.Routing;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Decision table of the pure routing-settings admin rules.</summary>
public sealed class RoutingSettingsRulesTests
{
    private static RoutingSettings Baseline() => RoutingSettings.CreateDefault(Guid.CreateVersion7());

    private static List<RoutingAgent> OneAgent() => [new RoutingAgent(Guid.CreateVersion7(), 1, 0)];

    private static bool Valid(RoutingSettings settings, IReadOnlyList<RoutingAgent>? agents = null)
        => RoutingSettingsRules.IsValid(settings, agents ?? OneAgent());

    [Fact]
    public void IsValid_BaselineSettings_ReturnsTrue() => Assert.True(Valid(Baseline()));

    [Fact]
    public void IsValid_NoAgentsAndNoWorkingDays_ReturnsTrue() => Assert.True(Valid(Baseline(), []));

    [Fact]
    public void IsValid_EmptyChannelAccountId_ReturnsFalse()
        => Assert.False(Valid(Baseline() with { ChannelAccountId = Guid.Empty }));

    [Fact]
    public void IsValid_UndefinedEnum_ReturnsFalse()
    {
        Assert.False(Valid(Baseline() with { Mode = (RoutingMode)42 }));
        Assert.False(Valid(Baseline() with { OnlinePolicy = (OnlinePolicy)42 }));
        Assert.False(Valid(Baseline() with { Visibility = (VisibilityMode)42 }));
        Assert.False(Valid(Baseline() with { OffHoursPolicy = (OffHoursPolicy)42 }));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(10_000, true)]
    [InlineData(10_001, false)]
    public void IsValid_MaxUnrepliedPerAgent_Boundaries(int value, bool expected)
        => Assert.Equal(expected, Valid(Baseline() with { MaxUnrepliedPerAgent = value }));

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(RoutingSettingsRules.MaxEscalationMinutes, true)]
    [InlineData(RoutingSettingsRules.MaxEscalationMinutes + 1, false)]
    public void IsValid_EscalateUnreadAfterMinutes_Boundaries(int value, bool expected)
        => Assert.Equal(expected, Valid(Baseline() with { EscalateUnreadAfterMinutes = value }));

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(10, true)]
    [InlineData(11, false)]
    public void IsValid_EscalationMaxExtraAgents_Boundaries(int value, bool expected)
        => Assert.Equal(expected, Valid(Baseline() with { EscalationMaxExtraAgents = value }));

    [Theory]
    [InlineData(-721, false)]
    [InlineData(-720, true)]
    [InlineData(840, true)]
    [InlineData(841, false)]
    public void IsValid_UtcOffsetMinutes_Boundaries(int value, bool expected)
        => Assert.Equal(expected, Valid(Baseline() with { UtcOffsetMinutes = (short)value }));

    [Theory]
    [InlineData(7, 0, 60, false)]
    [InlineData(6, 0, 60, true)]
    [InlineData(1, -1, 60, false)]
    [InlineData(1, 0, 60, true)]
    [InlineData(1, 1440, 60, true)]
    [InlineData(1, 1441, 60, false)]
    [InlineData(1, 0, -1, false)]
    [InlineData(1, 0, 0, true)]
    [InlineData(1, 0, 1440, true)]
    [InlineData(1, 0, 1441, false)]
    public void IsValid_WorkingDayWindow_Boundaries(int day, int start, int end, bool expected)
    {
        RoutingSettings settings = Baseline() with { WorkingDays = [new WorkingDay((byte)day, (short)start, (short)end)] };
        Assert.Equal(expected, Valid(settings));
    }

    [Theory]
    [InlineData(28, true)]
    [InlineData(29, false)]
    public void IsValid_WorkingDayCount_Boundaries(int count, bool expected)
    {
        WorkingDay[] days = new WorkingDay[count];
        for (int i = 0; i < count; i++)
        {
            days[i] = new WorkingDay((byte)(i % 7), 0, 60);
        }

        Assert.Equal(expected, Valid(Baseline() with { WorkingDays = days }));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void IsValid_AgentWeight_Boundaries(int weight, bool expected)
        => Assert.Equal(expected, Valid(Baseline(), [new RoutingAgent(Guid.CreateVersion7(), weight, 0)]));

    [Fact]
    public void IsValid_AgentPool_Boundaries()
    {
        Assert.False(Valid(Baseline(), [new RoutingAgent(Guid.Empty, 1, 0)]));

        Guid dup = Guid.CreateVersion7();
        Assert.False(Valid(Baseline(), [new RoutingAgent(dup, 1, 0), new RoutingAgent(dup, 1, 1)]));

        Assert.True(Valid(Baseline(), Pool(200)));
        Assert.False(Valid(Baseline(), Pool(201)));
    }

    [Fact]
    public void IsValid_NullArguments_Throw()
    {
        _ = Assert.Throws<ArgumentNullException>(() => RoutingSettingsRules.IsValid(null!, OneAgent()));
        _ = Assert.Throws<ArgumentNullException>(() => RoutingSettingsRules.IsValid(Baseline(), null!));
    }

    private static List<RoutingAgent> Pool(int count)
    {
        List<RoutingAgent> pool = new(count);
        for (int i = 0; i < count; i++)
        {
            pool.Add(new RoutingAgent(Guid.CreateVersion7(), 1, i));
        }

        return pool;
    }
}
