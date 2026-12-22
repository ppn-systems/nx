// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Messages.S2C;

/// <summary>
/// Push telling members of a small room that another member advanced their read position.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RoomReadReceiptEvent : PacketBase<RoomReadReceiptEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.RoomReadReceiptEvent;

    /// <summary>Room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Reading member.</summary>
    [SerializeOrder(1)]
    public Guid MemberId { get; set; }

    /// <summary>New last read room sequence.</summary>
    [SerializeOrder(2)]
    public long LastReadSeq { get; set; }
}
