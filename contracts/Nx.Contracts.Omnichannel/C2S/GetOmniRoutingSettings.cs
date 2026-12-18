// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Reads routing settings of a channel account.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetOmniRoutingSettings : PacketBase<GetOmniRoutingSettings>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.GetOmniRoutingSettings;

    /// <summary>Channel account identifier.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }
}
