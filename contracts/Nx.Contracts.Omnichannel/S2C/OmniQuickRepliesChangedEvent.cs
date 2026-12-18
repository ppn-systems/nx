// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.S2C;

/// <summary>
/// Unsolicited server push hinting that quick replies changed; the client refetches.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OmniQuickRepliesChangedEvent : PacketBase<OmniQuickRepliesChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.OmniQuickRepliesChangedEvent;

    /// <summary>Affected scope.</summary>
    [SerializeOrder(0)]
    public OmniQuickReplyScope Scope { get; set; }
}
