// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.S2C;

/// <summary>
/// Reply to <see cref="C2S.SyncRoom"/> carrying state-based delta rows and current room head sequence.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SyncRoomReply : PacketBase<SyncRoomReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SyncRoomReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(1)]
    public Guid RoomId { get; set; }

    /// <summary>Current room head sequence at read time.</summary>
    [SerializeOrder(2)]
    public long HeadSeq { get; set; }

    /// <summary>
    /// <see langword="true"/> when more changes than the requested limit existed: <see cref="Messages"/> is then
    /// the newest page, not a contiguous delta, and the client replaces its local copy.
    /// </summary>
    [SerializeOrder(3)]
    public bool HasMore { get; set; }

    /// <summary>Messages returned in ascending <see cref="MessageWire.RoomSeq"/> order.</summary>
    [SerializeOrder(4)]
    public MessageWire[] Messages { get; set; } = [];
}
