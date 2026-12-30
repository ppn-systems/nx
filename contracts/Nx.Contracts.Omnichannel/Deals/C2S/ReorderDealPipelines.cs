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
/// Sets the order of the active pipelines of one owner: the shared ones, or the caller's own. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ReorderDealPipelines : PacketBase<ReorderDealPipelines>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="PipelineIds"/>; must equal <c>DealRules.MaxActivePipelines</c>.</summary>
    public const int MaxPipelineIds = 50;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ReorderDealPipelines;

    /// <summary>Every active shared pipeline, or every active one of the caller, in the new order.</summary>
    [SerializeOrder(0)]
    public Guid[] PipelineIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.PipelineIds, MaxPipelineIds))
        {
            failureReason = "PipelineIds exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
