// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Polls.C2S;

/// <summary>
/// Lists who voted for one option of a poll with names, a page at a time.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListPollVoters : PacketBase<ListPollVoters>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.ListPollVoters;

    /// <summary>Room of the poll.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Message that carries the poll.</summary>
    [SerializeOrder(1)]
    public Guid MessageId { get; set; }

    /// <summary>Zero-based option.</summary>
    [SerializeOrder(2)]
    public int Option { get; set; }

    /// <summary>Member id the page starts after, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(3)]
    public Guid AfterMemberId { get; set; }

    /// <summary>Page size, at most 50.</summary>
    [SerializeOrder(4)]
    public int Limit { get; set; }
}
