// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;

namespace Nx.Contracts.Omnichannel.FriendRequests.S2C;

/// <summary>Reply to <see cref="C2S.AnswerChannelFriendInvite"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AnswerChannelFriendInviteReply : PacketBase<AnswerChannelFriendInviteReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.AnswerChannelFriendInviteReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Why nothing was done, or <see cref="ChannelFriendRequestRefusal.None"/>.</summary>
    [SerializeOrder(1)]
    public ChannelFriendRequestRefusal Refusal { get; set; }

    /// <summary>The card as stored now; <see cref="ChannelFriendInviteWire.HasInvite"/> is false when there is none to show.</summary>
    [SerializeOrder(2)]
    public ChannelFriendInviteWire Invite { get; set; } = new();
}
