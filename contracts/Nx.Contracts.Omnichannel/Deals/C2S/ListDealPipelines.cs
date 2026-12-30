// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Deals.C2S;

/// <summary>
/// Lists the pipelines the caller may see, with their steps: those they may use or change, and those that stand on a customer.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListDealPipelines : PacketBase<ListDealPipelines>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListDealPipelines;

    /// <summary>Include archived pipelines and steps.</summary>
    [SerializeOrder(0)]
    public bool IncludeArchived { get; set; }
}
