// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Contacts.C2S;

/// <summary>
/// Cancels an outgoing pending friend request sent by the caller.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CancelFriendRequest : PacketBase<CancelFriendRequest>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.CancelFriendRequest;

    /// <summary>Identifier of the outgoing friend request to cancel.</summary>
    [SerializeOrder(0)]
    public Guid RequestId { get; set; }
}
