// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Deals.C2S;

/// <summary>
/// Changes the need and the amount of an open deal.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpdateDeal : PacketBase<UpdateDeal>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Need"/>; must equal <c>DealRules.NeedMaxLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxNeed = 200 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.UpdateDeal;

    /// <summary>Deal identifier.</summary>
    [SerializeOrder(0)]
    public Guid DealId { get; set; }

    /// <summary>Version the change is based on.</summary>
    [SerializeOrder(1)]
    public long Version { get; set; }

    /// <summary>What the customer needs.</summary>
    [SerializeOrder(2)]
    public string Need { get; set; } = string.Empty;

    /// <summary>Amount in whole đồng, or <c>DealWire.NoAmount</c>.</summary>
    [SerializeOrder(3)]
    public long Amount { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Need, MaxNeed))
        {
            failureReason = "Need exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
