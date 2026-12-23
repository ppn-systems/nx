// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Linking.C2S;

/// <summary>
/// Starts a QR login on a platform linked by QR code.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StartQrLogin : PacketBase<StartQrLogin>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.StartQrLogin;

    /// <summary>Channel account to log in again, or <see cref="Guid.Empty"/> to connect an account.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Platform to link; it must match the account when <see cref="ChannelAccountId"/> is not empty.</summary>
    [SerializeOrder(1)]
    public ChannelKind Kind { get; set; }

    /// <summary>
    /// Egress proxy for a new account, or <see cref="Guid.Empty"/> for none. A login of an existing account uses its own
    /// assignment; a differing proxy is refused.
    /// </summary>
    [SerializeOrder(2)]
    public Guid ProxyId { get; set; }
}
