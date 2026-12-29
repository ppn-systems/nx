// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.FollowUps.S2C;

/// <summary>
/// Unsolicited server push to the member a follow-up is for: its time came.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class FollowUpDueEvent : PacketBase<FollowUpDueEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.FollowUpDueEvent;

    /// <summary>The follow-up that is due; it stays open.</summary>
    [SerializeOrder(0)]
    public FollowUpWire FollowUp { get; set; } = new();
}
