// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Deals.S2C;

/// <summary>
/// Unsolicited server push reporting changed steps. Archiving a step may have moved open deals to another one, and no
/// other event reports those moves: a client reads the deals it shows and its conversation rows again when this arrives.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DealStagesChangedEvent : PacketBase<DealStagesChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.DealStagesChangedEvent;

    /// <summary>Every step, archived ones included.</summary>
    [SerializeOrder(0)]
    public DealStageWire[] Stages { get; set; } = [];
}
