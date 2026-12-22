// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.FriendRequests.S2C;

/// <summary>
/// Reply to <see cref="C2S.FindChannelFriendByPhone"/> and <see cref="C2S.SendChannelFriendRequest"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChannelFriendRequestStartedReply : PacketBase<ChannelFriendRequestStartedReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ChannelFriendRequestStartedReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Why nothing was queued, or <see cref="ChannelFriendRequestRefusal.None"/>.</summary>
    [SerializeOrder(1)]
    public ChannelFriendRequestRefusal Refusal { get; set; }

    /// <summary>Identifier to poll with <see cref="C2S.GetChannelFriendRequest"/>.</summary>
    [SerializeOrder(2)]
    public Guid RequestId { get; set; }
}
