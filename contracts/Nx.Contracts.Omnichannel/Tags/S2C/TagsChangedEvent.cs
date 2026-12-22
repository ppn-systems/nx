// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Tags.S2C;

/// <summary>
/// Unsolicited server push reporting changed tags.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class TagsChangedEvent : PacketBase<TagsChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.TagsChangedEvent;

    /// <summary>Changed tags.</summary>
    [SerializeOrder(0)]
    public TagWire[] Tags { get; set; } = [];
}
