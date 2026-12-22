// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Rooms.C2S;

/// <summary>
/// Requests the list of mutual groups shared between the caller and <see cref="PeerMemberId"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListMutualGroups : PacketBase<ListMutualGroups>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.ListMutualGroups;

    /// <summary>Peer member identifier.</summary>
    [SerializeOrder(0)]
    public Guid PeerMemberId { get; set; }
}
