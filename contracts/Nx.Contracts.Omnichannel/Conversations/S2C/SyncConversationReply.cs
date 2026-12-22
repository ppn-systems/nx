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
/// Reply to <see cref="C2S.SyncConversation"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SyncConversationReply : PacketBase<SyncConversationReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SyncConversationReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(1)]
    public Guid ConversationId { get; set; }

    /// <summary>Whether more messages remain beyond <see cref="Messages"/>.</summary>
    [SerializeOrder(2)]
    public bool HasMore { get; set; }

    /// <summary>The change cursor the client stands at once it has applied <see cref="Messages"/>.</summary>
    [SerializeOrder(3)]
    public long Cursor { get; set; }

    /// <summary>Current state of the changed messages in cursor order; the newest page for a request without a cursor.</summary>
    [SerializeOrder(4)]
    public ChannelMessageWire[] Messages { get; set; } = [];
}
