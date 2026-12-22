// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Messages.C2S;

/// <summary>
/// Recalls a message: the row stays as a tombstone and its content is erased.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RecallMessage : PacketBase<RecallMessage>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.RecallMessage;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Target message identifier.</summary>
    [SerializeOrder(1)]
    public Guid MessageId { get; set; }
}
