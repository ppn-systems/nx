// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Polls.C2S;

/// <summary>
/// Replaces the caller's choice on a poll. A mask of <c>0</c> withdraws it.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class VotePoll : PacketBase<VotePoll>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.VotePoll;

    /// <summary>Room of the poll.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Message that carries the poll.</summary>
    [SerializeOrder(1)]
    public Guid MessageId { get; set; }

    /// <summary>One bit per chosen option, bit 0 for the first.</summary>
    [SerializeOrder(2)]
    public int OptionMask { get; set; }
}
