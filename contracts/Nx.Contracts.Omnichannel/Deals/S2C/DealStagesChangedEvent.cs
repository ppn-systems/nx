// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Deals.S2C;

/// <summary>
/// Unsolicited server push reporting changed steps or pipelines. Archiving a step or a pipeline may have moved open deals,
/// and no other event reports those moves: a client reads the deals it shows, its pipelines and its conversation rows again
/// when this arrives.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DealStagesChangedEvent : PacketBase<DealStagesChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.DealStagesChangedEvent;

    /// <summary>Every step of every pipeline, archived ones included; empty with <see cref="StagesOmitted"/>.</summary>
    [SerializeOrder(0)]
    public DealStageWire[] Stages { get; set; } = [];

    /// <summary>The default pipeline.</summary>
    [SerializeOrder(1)]
    public Guid DefaultPipelineId { get; set; }

    /// <summary>Too many steps for an event: it says only that they changed.</summary>
    [SerializeOrder(2)]
    public bool StagesOmitted { get; set; }
}
