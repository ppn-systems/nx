// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.S2C;

/// <summary>
/// Reply to <see cref="C2S.ListOmniQuickReplies"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListOmniQuickRepliesReply : PacketBase<ListOmniQuickRepliesReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListOmniQuickRepliesReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Topics.</summary>
    [SerializeOrder(1)]
    public OmniQuickReplyTopicWire[] Topics { get; set; } = [];

    /// <summary>Quick replies.</summary>
    [SerializeOrder(2)]
    public OmniQuickReplyWire[] QuickReplies { get; set; } = [];
}
