// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Polls.S2C;

/// <summary>
/// Reply to <see cref="C2S.ListPollVoters"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListPollVotersReply : PacketBase<ListPollVotersReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.ListPollVotersReply;

    /// <summary>Operation status; <c>Forbidden</c> for an anonymous poll, to everyone.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Voters in member id order.</summary>
    [SerializeOrder(1)]
    public PollVoterWire[] Voters { get; set; } = [];

    /// <summary>Whether more voters follow.</summary>
    [SerializeOrder(2)]
    public bool HasMore { get; set; }
}
