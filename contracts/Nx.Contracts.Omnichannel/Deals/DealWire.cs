// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Deals;

/// <summary>
/// One deal of a customer.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DealWire
{
    /// <summary>Value of <see cref="Amount"/> when no amount has been entered.</summary>
    public const long NoAmount = -1;

    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static DealWire Create() => new();

    /// <summary>Deal identifier.</summary>
    [SerializeOrder(0)]
    public Guid DealId { get; set; }

    /// <summary>Contact the deal belongs to.</summary>
    [SerializeOrder(1)]
    public Guid ContactId { get; set; }

    /// <summary>Step the deal stands on.</summary>
    [SerializeOrder(2)]
    public Guid StageId { get; set; }

    /// <summary>What the customer needs, as an agent wrote it.</summary>
    [SerializeOrder(3)]
    public string Need { get; set; } = string.Empty;

    /// <summary>Amount in whole đồng, or <see cref="NoAmount"/>.</summary>
    [SerializeOrder(4)]
    public long Amount { get; set; }

    /// <summary>Open, won or lost.</summary>
    [SerializeOrder(5)]
    public DealOutcome Outcome { get; set; }

    /// <summary>Why the deal was lost.</summary>
    [SerializeOrder(6)]
    public DealLostReason LostReason { get; set; }

    /// <summary>Member who opened it; <see cref="Guid.Empty"/> = the system.</summary>
    [SerializeOrder(7)]
    public Guid OpenedByMemberId { get; set; }

    /// <summary>Channel account the deal began on; <see cref="Guid.Empty"/> for a customer without a conversation.</summary>
    [SerializeOrder(8)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>When it was opened.</summary>
    [SerializeOrder(9)]
    public long OpenedAtUnixMs { get; set; }

    /// <summary>When it was last changed.</summary>
    [SerializeOrder(10)]
    public long ChangedAtUnixMs { get; set; }

    /// <summary>When it was closed; 0 while open.</summary>
    [SerializeOrder(11)]
    public long ClosedAtUnixMs { get; set; }

    /// <summary>Member who closed it; <see cref="Guid.Empty"/> while open.</summary>
    [SerializeOrder(12)]
    public Guid ClosedByMemberId { get; set; }

    /// <summary>Version every write of the deal names; a write based on an older one is refused.</summary>
    [SerializeOrder(13)]
    public long Version { get; set; }
}
