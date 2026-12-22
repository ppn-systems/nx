// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Conversations.C2S;

/// <summary>
/// Reads stored messages older than a sequence and, when none are stored, asks the provider connector for older history.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class LoadOlderConversationHistory : PacketBase<LoadOlderConversationHistory>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.LoadOlderConversationHistory;

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Return messages with a sequence lower than this value.</summary>
    [SerializeOrder(1)]
    public long BeforeSeq { get; set; }

    /// <summary>Maximum number of messages to return (clamped to 1..100).</summary>
    [SerializeOrder(2)]
    public int Limit { get; set; }
}
