// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Sets the agent reaction on a message. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ReactOmniMessage : PacketBase<ReactOmniMessage>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ReactOmniMessage;

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Message identifier.</summary>
    [SerializeOrder(1)]
    public Guid MessageId { get; set; }

    /// <summary>Reaction, or <c>None</c> to clear.</summary>
    [SerializeOrder(2)]
    public OmniReaction Reaction { get; set; }
}
