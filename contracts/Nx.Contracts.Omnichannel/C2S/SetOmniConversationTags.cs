// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Replaces the tags of a conversation. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetOmniConversationTags : PacketBase<SetOmniConversationTags>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SetOmniConversationTags;

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>New tag set.</summary>
    [SerializeOrder(1)]
    public Guid[] TagIds { get; set; } = [];
}
