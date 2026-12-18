// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Creates or updates a quick-reply topic.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertOmniQuickReplyTopic : PacketBase<UpsertOmniQuickReplyTopic>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.UpsertOmniQuickReplyTopic;

    /// <summary>Topic to store.</summary>
    [SerializeOrder(0)]
    public OmniQuickReplyTopicWire Topic { get; set; } = new();
}
