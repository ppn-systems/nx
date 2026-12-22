// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Rooms.C2S;

/// <summary>
/// Turns the per-room "block sharing" deterrence flag on or off.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetRoomBlockSharing : PacketBase<SetRoomBlockSharing>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SetRoomBlockSharing;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Requested flag value.</summary>
    [SerializeOrder(1)]
    public bool IsBlocked { get; set; }
}
