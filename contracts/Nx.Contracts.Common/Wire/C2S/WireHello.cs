// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Common.Wire.C2S;

/// <summary>
/// First application packet sent on every connection after the Nalix handshake or session resume.
/// Declares the exact <see cref="WireProtocol.Version"/> this client speaks.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class WireHello : PacketBase<WireHello>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Build"/>; must equal a fixed product bound (no service limit).</summary>
    public const int MaxBuild = 64;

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

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Build, MaxBuild))
        {
            failureReason = "Build exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
