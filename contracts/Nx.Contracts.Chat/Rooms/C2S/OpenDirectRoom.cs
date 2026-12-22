// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Rooms.C2S;

/// <summary>
/// Opens or lazily creates the canonical 1-1 direct message room with another member in the same organization.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OpenDirectRoom : PacketBase<OpenDirectRoom>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.OpenDirectRoom;

    /// <summary>Target peer member identifier in the caller's organization.</summary>
    [SerializeOrder(0)]
    public Guid PeerMemberId { get; set; }
}
