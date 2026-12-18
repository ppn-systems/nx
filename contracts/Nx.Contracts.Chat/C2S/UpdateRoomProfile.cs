// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.C2S;

/// <summary>
/// Updates a group or channel's display name, topic, and S3-backed avatar object identifier.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpdateRoomProfile : PacketBase<UpdateRoomProfile>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.UpdateRoomProfile;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Updated group/channel name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Updated group/channel topic.</summary>
    [SerializeOrder(2)]
    public string Topic { get; set; } = string.Empty;

    /// <summary>Committed S3 avatar object identifier, or <see cref="Guid.Empty"/> to leave unchanged or clear.</summary>
    [SerializeOrder(3)]
    public Guid AvatarObjectId { get; set; }
}
