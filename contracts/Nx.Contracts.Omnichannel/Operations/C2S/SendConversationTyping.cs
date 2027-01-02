// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Operations.C2S;

/// <summary>Sends an outbound typing indicator for an omnichannel conversation.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SendConversationTyping : PacketBase<SendConversationTyping>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SendConversationTyping;

    /// <summary>Target omnichannel conversation id.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Whether the agent is currently typing.</summary>
    [SerializeOrder(1)]
    public bool IsTyping { get; set; }
}
