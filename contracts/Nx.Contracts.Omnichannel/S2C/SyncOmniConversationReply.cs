// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.S2C;

/// <summary>
/// Reply to <see cref="C2S.SyncOmniConversation"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SyncOmniConversationReply : PacketBase<SyncOmniConversationReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SyncOmniConversationReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(1)]
    public Guid ConversationId { get; set; }

    /// <summary>Latest conversation sequence.</summary>
    [SerializeOrder(2)]
    public long HeadSeq { get; set; }

    /// <summary>Whether more messages remain beyond <see cref="Messages"/>.</summary>
    [SerializeOrder(3)]
    public bool Limited { get; set; }

    /// <summary>Messages in ascending sequence order.</summary>
    [SerializeOrder(4)]
    public OmniMessageWire[] Messages { get; set; } = [];
}
