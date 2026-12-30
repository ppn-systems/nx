// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Deals.C2S;

/// <summary>
/// Makes a shared pipeline for everybody the one deals start in. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetDefaultDealPipeline : PacketBase<SetDefaultDealPipeline>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SetDefaultDealPipeline;

    /// <summary>Pipeline identifier.</summary>
    [SerializeOrder(0)]
    public Guid PipelineId { get; set; }
}
