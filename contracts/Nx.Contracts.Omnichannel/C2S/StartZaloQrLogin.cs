// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Starts a Zalo personal QR login.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StartZaloQrLogin : PacketBase<StartZaloQrLogin>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.StartZaloQrLogin;

    /// <summary>Channel account to log in again, or <see cref="Guid.Empty"/> to connect an account.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }
}
