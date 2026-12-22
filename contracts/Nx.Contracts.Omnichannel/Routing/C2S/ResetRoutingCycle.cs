// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Routing.C2S;

/// <summary>
/// Restarts the distribution cycle of a channel account. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ResetRoutingCycle : PacketBase<ResetRoutingCycle>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ResetRoutingCycle;

    /// <summary>Channel account identifier.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }
}
