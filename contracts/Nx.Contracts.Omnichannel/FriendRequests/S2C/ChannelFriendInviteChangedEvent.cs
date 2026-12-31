// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Omnichannel.Messages;

namespace Nx.Contracts.Omnichannel.FriendRequests.S2C;

/// <summary>Unsolicited server push of a received friend request that changed. It is not a message and counts as nothing unread.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChannelFriendInviteChangedEvent : PacketBase<ChannelFriendInviteChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ChannelFriendInviteChangedEvent;

    /// <summary>Conversation of the request.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Message that carries the request.</summary>
    [SerializeOrder(1)]
    public Guid MessageId { get; set; }

    /// <summary>The card as stored now.</summary>
    [SerializeOrder(2)]
    public ChannelFriendInviteWire Invite { get; set; } = new();
}
