// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Sends a customer reply quoting an earlier message.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SendOmniQuotedReply : PacketBase<SendOmniQuotedReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SendOmniQuotedReply;

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Client-generated dedupe identifier.</summary>
    [SerializeOrder(1)]
    public Guid ClientMessageId { get; set; }

    /// <summary>Reply text.</summary>
    [SerializeOrder(2)]
    public string Body { get; set; } = string.Empty;

    /// <summary>Quoted message identifier.</summary>
    [SerializeOrder(3)]
    public Guid QuotedMessageId { get; set; }
}
