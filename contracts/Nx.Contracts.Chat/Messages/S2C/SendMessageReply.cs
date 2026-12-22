// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Messages.S2C;

/// <summary>
/// Durable acknowledgement for <see cref="C2S.SendMessage"/> carrying the assigned <see cref="MessageId"/> and <see cref="RoomSeq"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SendMessageReply : PacketBase<SendMessageReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SendMessageReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(1)]
    public Guid RoomId { get; set; }

    /// <summary>Echoed client idempotency key.</summary>
    [SerializeOrder(2)]
    public Guid ClientMessageId { get; set; }

    /// <summary>Durable server-assigned message identifier.</summary>
    [SerializeOrder(3)]
    public Guid MessageId { get; set; }

    /// <summary>Durable gapless per-room sequence assigned to this message.</summary>
    [SerializeOrder(4)]
    public long RoomSeq { get; set; }

    /// <summary>Server commit timestamp in UTC Unix milliseconds.</summary>
    [SerializeOrder(5)]
    public long CreatedAtUnixMs { get; set; }
}
