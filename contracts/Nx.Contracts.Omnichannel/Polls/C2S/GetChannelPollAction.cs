// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Polls.C2S;

/// <summary>Asks where a poll act of the caller stands, after a lost reply or a reconnect.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetChannelPollAction : PacketBase<GetChannelPollAction>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.GetChannelPollAction;

    /// <summary>Client-generated id of this request; the same id never asks twice.</summary>
    [SerializeOrder(0)]
    public Guid ClientRequestId { get; set; }
}
