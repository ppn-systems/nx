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
/// Sets the order of the active steps of one pipeline. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ReorderDealStages : PacketBase<ReorderDealStages>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="StageIds"/>; must equal <c>DealStageRules.MaxActive</c>.</summary>
    public const int MaxStageIds = 8;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ReorderDealStages;

    /// <summary>Every active step of one pipeline, in the new order.</summary>
    [SerializeOrder(0)]
    public Guid[] StageIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.StageIds, MaxStageIds))
        {
            failureReason = "StageIds exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
