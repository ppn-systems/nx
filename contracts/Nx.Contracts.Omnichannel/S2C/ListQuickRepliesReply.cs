// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.S2C;

/// <summary>
/// Reply to <see cref="C2S.ListQuickReplies"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListQuickRepliesReply : PacketBase<ListQuickRepliesReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListQuickRepliesReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Topics.</summary>
    [SerializeOrder(1)]
    public QuickReplyTopicWire[] Topics { get; set; } = [];

    /// <summary>Quick replies.</summary>
    [SerializeOrder(2)]
    public QuickReplyWire[] QuickReplies { get; set; } = [];
}
