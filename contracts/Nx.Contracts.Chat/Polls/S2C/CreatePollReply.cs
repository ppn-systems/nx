// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Polls.S2C;

/// <summary>
/// Reply to <see cref="C2S.CreatePoll"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CreatePollReply : PacketBase<CreatePollReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.CreatePollReply;

    /// <summary>Operation status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The message with its poll, one element when accepted and none otherwise.</summary>
    [SerializeOrder(1)]
    public MessageWire[] Messages { get; set; } = [];
}
