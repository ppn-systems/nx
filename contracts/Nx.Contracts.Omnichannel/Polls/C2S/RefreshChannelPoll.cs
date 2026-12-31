// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Polls.C2S;

/// <summary>Asks the provider connector for the results of one poll. Sent only when an agent presses the button.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RefreshChannelPoll : PacketBase<RefreshChannelPoll>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.RefreshChannelPoll;

    /// <summary>Conversation of the poll.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Message of the poll.</summary>
    [SerializeOrder(1)]
    public Guid MessageId { get; set; }
}
