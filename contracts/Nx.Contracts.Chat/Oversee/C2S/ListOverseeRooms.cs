// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Oversee.C2S;

/// <summary>
/// Requests a keyset page of non-member channels the caller may review in oversee mode.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListOverseeRooms : PacketBase<ListOverseeRooms>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.ListOverseeRooms;

    /// <summary>Maximum number of rooms requested (server clamps to <c>1..200</c>).</summary>
    [SerializeOrder(0)]
    public int Limit { get; set; }

    /// <summary>Exclusive keyset cursor; <see cref="Guid.Empty"/> requests the first page.</summary>
    [SerializeOrder(1)]
    public Guid AfterRoomId { get; set; }
}
