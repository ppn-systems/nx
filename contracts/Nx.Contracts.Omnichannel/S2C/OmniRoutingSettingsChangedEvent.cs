// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.S2C;

/// <summary>
/// Unsolicited server push reporting changed routing settings; the client refetches.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OmniRoutingSettingsChangedEvent : PacketBase<OmniRoutingSettingsChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.OmniRoutingSettingsChangedEvent;

    /// <summary>Affected channel account.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }
}
