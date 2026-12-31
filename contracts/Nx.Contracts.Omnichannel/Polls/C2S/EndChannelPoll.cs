// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Polls.C2S;

/// <summary>Ends a poll of the connected account. It cannot be reopened.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class EndChannelPoll : PacketBase<EndChannelPoll>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.EndChannelPoll;

    /// <summary>Client-generated id of this request; the same id never asks twice.</summary>
    [SerializeOrder(0)]
    public Guid ClientRequestId { get; set; }

    /// <summary>Conversation of the poll.</summary>
    [SerializeOrder(1)]
    public Guid ConversationId { get; set; }

    /// <summary>Message of the poll.</summary>
    [SerializeOrder(2)]
    public Guid MessageId { get; set; }
}
