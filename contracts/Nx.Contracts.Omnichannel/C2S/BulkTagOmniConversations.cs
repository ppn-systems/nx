// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Adds and removes tags on many conversations.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class BulkTagOmniConversations : PacketBase<BulkTagOmniConversations>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.BulkTagOmniConversations;

    /// <summary>Target conversations.</summary>
    [SerializeOrder(0)]
    public Guid[] ConversationIds { get; set; } = [];

    /// <summary>Tags to add.</summary>
    [SerializeOrder(1)]
    public Guid[] AddTagIds { get; set; } = [];

    /// <summary>Tags to remove.</summary>
    [SerializeOrder(2)]
    public Guid[] RemoveTagIds { get; set; } = [];
}
