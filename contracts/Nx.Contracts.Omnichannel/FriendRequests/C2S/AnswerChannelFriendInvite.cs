// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.FriendRequests.C2S;

/// <summary>Answers one friend request a channel account received. Replies with <c>AnswerChannelFriendInviteReply</c>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AnswerChannelFriendInvite : PacketBase<AnswerChannelFriendInvite>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.AnswerChannelFriendInvite;

    /// <summary>Conversation of the request.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Message that carries the request.</summary>
    [SerializeOrder(1)]
    public Guid MessageId { get; set; }

    /// <summary>What to do with it.</summary>
    [SerializeOrder(2)]
    public ChannelFriendInviteAnswer Answer { get; set; }
}
