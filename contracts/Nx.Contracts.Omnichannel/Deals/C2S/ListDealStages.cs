// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Deals.C2S;

/// <summary>
/// Lists the steps of the deals of the organization.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListDealStages : PacketBase<ListDealStages>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListDealStages;

    /// <summary>Include archived steps.</summary>
    [SerializeOrder(0)]
    public bool IncludeArchived { get; set; }
}
