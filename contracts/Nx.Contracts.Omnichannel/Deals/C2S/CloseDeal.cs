// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Deals.C2S;

/// <summary>
/// Closes an open deal as won or lost.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CloseDeal : PacketBase<CloseDeal>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.CloseDeal;

    /// <summary>Deal identifier.</summary>
    [SerializeOrder(0)]
    public Guid DealId { get; set; }

    /// <summary>Version the change is based on.</summary>
    [SerializeOrder(1)]
    public long Version { get; set; }

    /// <summary>Won or lost.</summary>
    [SerializeOrder(2)]
    public DealOutcome Outcome { get; set; }

    /// <summary>Amount in whole đồng; required when won, otherwise <c>DealWire.NoAmount</c> keeps the entered one.</summary>
    [SerializeOrder(3)]
    public long Amount { get; set; }

    /// <summary>Required when lost.</summary>
    [SerializeOrder(4)]
    public DealLostReason LostReason { get; set; }
}
