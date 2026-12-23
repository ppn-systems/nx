// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Reports;

/// <summary>
/// The figures of one day.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CareDayWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static CareDayWire Create() => new();

    /// <summary>Start of the day at the requested offset, Unix milliseconds.</summary>
    [SerializeOrder(0)]
    public long DayStartAtUnixMs { get; set; }

    /// <summary>The figures of the day.</summary>
    [SerializeOrder(1)]
    public CareFiguresWire Figures { get; set; } = new();
}
