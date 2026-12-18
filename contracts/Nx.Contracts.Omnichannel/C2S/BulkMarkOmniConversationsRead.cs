// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Marks many conversations read.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class BulkMarkOmniConversationsRead : PacketBase<BulkMarkOmniConversationsRead>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.BulkMarkOmniConversationsRead;

    /// <summary>Target conversations.</summary>
    [SerializeOrder(0)]
    public Guid[] ConversationIds { get; set; } = [];
}
