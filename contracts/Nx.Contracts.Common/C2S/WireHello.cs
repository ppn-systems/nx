// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Common.C2S;

/// <summary>
/// First application packet sent on every connection after the Nalix handshake or session resume.
/// Declares the exact <see cref="WireProtocol.Version"/> this client speaks.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class WireHello : PacketBase<WireHello>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => SharedOpCode.WireHello;

    /// <summary>Application wire protocol version (<see cref="WireProtocol.Version"/>).</summary>
    [SerializeOrder(0)]
    public ushort ProtocolVersion { get; set; } = WireProtocol.Version;

    /// <summary>Client platform for diagnostics only.</summary>
    [SerializeOrder(1)]
    public ClientPlatform Platform { get; set; }

    /// <summary>Client build identifier for diagnostics only.</summary>
    [SerializeOrder(2)]
    public string Build { get; set; } = string.Empty;
}
