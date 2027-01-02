// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Messages.C2S;

/// <summary>
/// Sets the agent reaction on a message. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetChannelMessageReaction : PacketBase<SetChannelMessageReaction>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SetChannelMessageReaction;

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Message identifier.</summary>
    [SerializeOrder(1)]
    public Guid MessageId { get; set; }

    /// <summary>Reaction, or <c>None</c> to clear.</summary>
    [SerializeOrder(2)]
    public Reaction Reaction { get; set; }
}
