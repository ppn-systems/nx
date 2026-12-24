// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Polls.S2C;

/// <summary>
/// Reply to <see cref="C2S.GetPolls"/>. Ids the caller may not see are left out.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetPollsReply : PacketBase<GetPollsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.GetPollsReply;

    /// <summary>Operation status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Messages answered, in the order of <see cref="Polls"/>.</summary>
    [SerializeOrder(1)]
    public Guid[] MessageIds { get; set; } = [];

    /// <summary>Their polls, with the caller's choice.</summary>
    [SerializeOrder(2)]
    public PollWire[] Polls { get; set; } = [];
}
