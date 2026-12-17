// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.S2C;

/// <summary>
/// Reply to <see cref="C2S.OpenDirectRoom"/> or <see cref="C2S.CreateChannel"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OpenRoomReply : PacketBase<OpenRoomReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.OpenRoomReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Opened or created room identifier.</summary>
    [SerializeOrder(1)]
    public Guid RoomId { get; set; }

    /// <summary>Room kind.</summary>
    [SerializeOrder(2)]
    public RoomKindWire Kind { get; set; } = RoomKindWire.Direct;

    /// <summary>Whether the room was newly created by this request.</summary>
    [SerializeOrder(3)]
    public bool Created { get; set; }

    /// <summary>Current room timeline head sequence.</summary>
    [SerializeOrder(4)]
    public long LastSeq { get; set; }

    /// <summary>Current room metadata version.</summary>
    [SerializeOrder(5)]
    public int MetadataVersion { get; set; }
}
