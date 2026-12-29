// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.FollowUps.S2C;

/// <summary>
/// Reply to <see cref="C2S.FinishFollowUp"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class FinishFollowUpReply : PacketBase<FinishFollowUpReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.FinishFollowUpReply;

    /// <summary>Operation outcome status; <see cref="OpStatus.Stale"/> when the follow-up was changed since the caller read it.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The open follow-up of the customer now (Ok or Stale); an empty id when there is none.</summary>
    [SerializeOrder(1)]
    public FollowUpWire Open { get; set; } = new();
}
