// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Conversations.S2C;

/// <summary>
/// Unsolicited server push, sent to a member who could see a conversation and no longer can. It carries the id and
/// nothing else: not why, not who took over and nothing of what is in the conversation.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ConversationRemovedEvent : PacketBase<ConversationRemovedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ConversationRemovedEvent;

    /// <summary>The conversation the member no longer sees.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }
}
