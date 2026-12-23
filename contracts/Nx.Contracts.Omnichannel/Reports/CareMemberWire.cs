// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Reports;

/// <summary>
/// The figures of one member.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CareMemberWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static CareMemberWire Create() => new();

    /// <summary>Member identifier.</summary>
    [SerializeOrder(0)]
    public Guid MemberId { get; set; }

    /// <summary>Display name; empty for an erased member.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Whether the member's personal data was erased.</summary>
    [SerializeOrder(2)]
    public bool IsErased { get; set; }

    /// <summary>Replies sent in the period.</summary>
    [SerializeOrder(3)]
    public int Replies { get; set; }

    /// <summary>Waits this member ended in the period.</summary>
    [SerializeOrder(4)]
    public int AnsweredWaits { get; set; }

    /// <summary>Median of those waits in milliseconds; 0 when there is none.</summary>
    [SerializeOrder(5)]
    public long MedianWaitMs { get; set; }

    /// <summary>Open conversations assigned to the member now.</summary>
    [SerializeOrder(6)]
    public int AssignedNow { get; set; }
}
