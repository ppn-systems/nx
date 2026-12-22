// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Contacts.C2S;

/// <summary>
/// Removes an existing friend from the caller's contact list.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RemoveFriend : PacketBase<RemoveFriend>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.RemoveFriend;

    /// <summary>Member identifier of the friend to remove.</summary>
    [SerializeOrder(0)]
    public Guid PeerMemberId { get; set; }
}
