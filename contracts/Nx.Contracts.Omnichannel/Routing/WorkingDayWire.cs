// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Routing;

/// <summary>
/// Working hours of one weekday.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class WorkingDayWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static WorkingDayWire Create() => new();

    /// <summary>Day of week, <c>0</c> Sunday through <c>6</c> Saturday.</summary>
    [SerializeOrder(0)]
    public byte DayOfWeek { get; set; }

    /// <summary>Start minute of day.</summary>
    [SerializeOrder(1)]
    public short StartMinute { get; set; }

    /// <summary>End minute of day.</summary>
    [SerializeOrder(2)]
    public short EndMinute { get; set; }
}
