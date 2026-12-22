// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.FriendRequests.S2C;

/// <summary>
/// Reply to <see cref="C2S.GetChannelFriendRequest"/>. It never carries a phone, a greeting or a provider user id.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetChannelFriendRequestReply : PacketBase<GetChannelFriendRequestReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.GetChannelFriendRequestReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Progress or outcome of the request.</summary>
    [SerializeOrder(1)]
    public ChannelFriendRequestStatus RequestStatus { get; set; }

    /// <summary>Display name of the found user; empty unless <see cref="ChannelFriendRequestStatus.Found"/>.</summary>
    [SerializeOrder(2)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Short machine code of the failure; empty when there was none.</summary>
    [SerializeOrder(3)]
    public string ErrorCode { get; set; } = string.Empty;
}
