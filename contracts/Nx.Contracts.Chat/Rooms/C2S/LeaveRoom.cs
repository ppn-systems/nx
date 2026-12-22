// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Rooms.C2S;

/// <summary>
/// Removes the caller from a non-managed channel. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class LeaveRoom : PacketBase<LeaveRoom>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.LeaveRoom;

    /// <summary>Channel identifier to leave.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }
}
