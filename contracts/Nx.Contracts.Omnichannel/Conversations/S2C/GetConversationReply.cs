// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Conversations.S2C;

/// <summary>
/// Reply to <see cref="C2S.GetConversation"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetConversationReply : PacketBase<GetConversationReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.GetConversationReply;

    /// <summary>Operation outcome status; <c>NotFound</c> also for a conversation the caller may not see.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The conversation when <see cref="Status"/> is <c>Ok</c>, otherwise empty.</summary>
    [SerializeOrder(1)]
    public ConversationWire Conversation { get; set; } = new();
}
