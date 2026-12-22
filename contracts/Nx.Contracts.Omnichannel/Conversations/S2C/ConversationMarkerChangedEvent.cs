// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Conversations.S2C;

/// <summary>
/// Unsolicited server push delivering the pin, mute and manual-unread state of one conversation.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ConversationMarkerChangedEvent : PacketBase<ConversationMarkerChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ConversationMarkerChangedEvent;

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Whether the conversation is pinned.</summary>
    [SerializeOrder(1)]
    public bool Pinned { get; set; }

    /// <summary>End of the mute as Unix milliseconds, <c>0</c> when not muted, <c>-1</c> when muted forever.</summary>
    [SerializeOrder(2)]
    public long MutedUntilUnixMs { get; set; }

    /// <summary>Whether the conversation is manually marked unread.</summary>
    [SerializeOrder(3)]
    public bool ManualUnread { get; set; }
}
