// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.FollowUps.S2C;

/// <summary>
/// Reply to <see cref="C2S.GetFollowUps"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetFollowUpsReply : PacketBase<GetFollowUpsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.GetFollowUpsReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The open follow-up; an empty id when there is none.</summary>
    [SerializeOrder(1)]
    public FollowUpWire Open { get; set; } = new();

    /// <summary>At most 20 finished follow-ups, the latest first.</summary>
    [SerializeOrder(2)]
    public FollowUpWire[] Finished { get; set; } = [];
}
