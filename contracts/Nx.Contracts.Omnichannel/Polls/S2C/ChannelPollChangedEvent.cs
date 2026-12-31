// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Omnichannel.Messages;

namespace Nx.Contracts.Omnichannel.Polls.S2C;

/// <summary>Unsolicited server push of a poll that changed. It is not a message and counts as nothing unread.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChannelPollChangedEvent : PacketBase<ChannelPollChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ChannelPollChangedEvent;

    /// <summary>Conversation of the poll.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Message of the poll.</summary>
    [SerializeOrder(1)]
    public Guid MessageId { get; set; }

    /// <summary>The poll as stored now.</summary>
    [SerializeOrder(2)]
    public ChannelPollWire Poll { get; set; } = new();
}
