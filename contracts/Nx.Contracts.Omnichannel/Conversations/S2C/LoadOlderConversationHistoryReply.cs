// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;

namespace Nx.Contracts.Omnichannel.Conversations.S2C;

/// <summary>
/// Reply to <see cref="C2S.LoadOlderConversationHistory"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class LoadOlderConversationHistoryReply : PacketBase<LoadOlderConversationHistoryReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.LoadOlderConversationHistoryReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(1)]
    public Guid ConversationId { get; set; }

    /// <summary>What the request ended in.</summary>
    [SerializeOrder(2)]
    public ConversationHistoryLoadState State { get; set; }

    /// <summary>Provider fetch command created by this call; empty unless <see cref="State"/> is fetching and this call created it.</summary>
    [SerializeOrder(3)]
    public Guid CommandId { get; set; }

    /// <summary>Stored older messages in ascending sequence order.</summary>
    [SerializeOrder(4)]
    public ChannelMessageWire[] Messages { get; set; } = [];
}
