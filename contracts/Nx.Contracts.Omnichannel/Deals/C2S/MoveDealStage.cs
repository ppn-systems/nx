// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Deals.C2S;

/// <summary>
/// Moves an open deal to another step.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class MoveDealStage : PacketBase<MoveDealStage>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.MoveDealStage;

    /// <summary>Deal identifier.</summary>
    [SerializeOrder(0)]
    public Guid DealId { get; set; }

    /// <summary>Version the change is based on.</summary>
    [SerializeOrder(1)]
    public long Version { get; set; }

    /// <summary>Target step.</summary>
    [SerializeOrder(2)]
    public Guid StageId { get; set; }
}
