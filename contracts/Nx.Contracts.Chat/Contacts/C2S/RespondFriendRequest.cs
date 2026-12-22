// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Contacts.C2S;

/// <summary>
/// Accepts or rejects an incoming friend request.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RespondFriendRequest : PacketBase<RespondFriendRequest>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.RespondFriendRequest;

    /// <summary>Identifier of the incoming friend request.</summary>
    [SerializeOrder(0)]
    public Guid RequestId { get; set; }

    /// <summary>True to accept and become friends; false to reject.</summary>
    [SerializeOrder(1)]
    public bool Accept { get; set; }
}
