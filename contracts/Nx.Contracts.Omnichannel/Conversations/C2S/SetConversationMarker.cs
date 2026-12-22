// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Conversations.C2S;

/// <summary>
/// Sets one marker (pin, mute or manual unread) of a conversation. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetConversationMarker : PacketBase<SetConversationMarker>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SetConversationMarker;

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Which marker to change.</summary>
    [SerializeOrder(1)]
    public ConversationMarkerKind Kind { get; set; }

    /// <summary>Whether the marker is switched on (<see langword="true"/>) or off.</summary>
    [SerializeOrder(2)]
    public bool Enabled { get; set; }

    /// <summary>For a mute that is switched on: the end of the mute as Unix milliseconds, or <c>-1</c> for forever. <c>0</c> otherwise.</summary>
    [SerializeOrder(3)]
    public long MuteUntilUnixMs { get; set; }
}
