// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.FriendRequests.C2S;

/// <summary>
/// Withdraws one friend request a channel account sent: one request per packet; it names the sent request, never a person.
/// Replies with <c>ChannelFriendRequestStartedReply</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UndoChannelFriendRequest : PacketBase<UndoChannelFriendRequest>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.UndoChannelFriendRequest;

    /// <summary>Channel account that sent the request.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>The <c>RequestId</c> that <c>SendChannelFriendRequest</c> returned.</summary>
    [SerializeOrder(1)]
    public Guid SendRequestId { get; set; }
}
