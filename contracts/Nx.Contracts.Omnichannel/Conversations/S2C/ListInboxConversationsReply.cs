// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Conversations.S2C;

/// <summary>
/// Reply to <see cref="C2S.ListInboxConversations"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListInboxConversationsReply : PacketBase<ListInboxConversationsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListInboxConversationsReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The page, in order.</summary>
    [SerializeOrder(1)]
    public ConversationWire[] Conversations { get; set; } = [];

    /// <summary>Where the next page starts; <see cref="Guid.Empty"/> at the end.</summary>
    [SerializeOrder(2)]
    public Guid NextConversationId { get; set; }

    /// <summary>Goes with <see cref="NextConversationId"/>. An opaque value, to be sent back as it is.</summary>
    [SerializeOrder(3)]
    public long NextPosition { get; set; }
}
