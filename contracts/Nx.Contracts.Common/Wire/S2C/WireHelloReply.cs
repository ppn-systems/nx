// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Common.Wire.S2C;

/// <summary>
/// Server reply to <see cref="C2S.WireHello"/> carrying the negotiation outcome and required protocol version.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class WireHelloReply : PacketBase<WireHelloReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => SharedOpCode.WireHelloReply;

    /// <summary>Outcome of the protocol check.</summary>
    [SerializeOrder(0)]
    public WireHelloStatus Status { get; set; }

    /// <summary>Protocol version required by the server (<see cref="WireProtocol.Version"/>).</summary>
    [SerializeOrder(1)]
    public ushort RequiredVersion { get; set; }
}
