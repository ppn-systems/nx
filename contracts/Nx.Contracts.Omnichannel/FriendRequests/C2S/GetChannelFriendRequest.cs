// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.FriendRequests.C2S;

/// <summary>
/// Reads the status of a friend lookup or friend request started by the caller. Replies with <c>GetChannelFriendRequestReply</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetChannelFriendRequest : PacketBase<GetChannelFriendRequest>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.GetChannelFriendRequest;

    /// <summary>Request id returned when the lookup or request was started.</summary>
    [SerializeOrder(0)]
    public Guid RequestId { get; set; }
}
