// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Conversations.C2S;

/// <summary>
/// Syncs the state of one conversation's messages after a change cursor.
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

    /// <summary>
    /// The change cursor the client stands at: messages new or changed after it are returned. <c>0</c> = the client
    /// has none and gets the newest page.
    /// </summary>
    [SerializeOrder(1)]
    public long AfterModSeq { get; set; }

    /// <summary>Maximum number of messages to return.</summary>
    [SerializeOrder(2)]
    public int Limit { get; set; }
}
