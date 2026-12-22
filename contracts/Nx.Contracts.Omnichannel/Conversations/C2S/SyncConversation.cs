// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Conversations.C2S;

/// <summary>
/// Syncs one conversation's messages after a sequence.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SyncConversation : PacketBase<SyncConversation>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SyncConversation;

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Return messages with a sequence greater than this value.</summary>
    [SerializeOrder(1)]
    public long AfterSeq { get; set; }

    /// <summary>Maximum number of messages to return.</summary>
    [SerializeOrder(2)]
    public int Limit { get; set; }
}
