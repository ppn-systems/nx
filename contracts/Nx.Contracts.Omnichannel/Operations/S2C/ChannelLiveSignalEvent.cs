// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Operations.S2C;

/// <summary>Unsolicited server push delivering a live channel signal (typing, receipt, sync, VoIP).</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChannelLiveSignalEvent : PacketBase<ChannelLiveSignalEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ChannelLiveSignalEvent;

    /// <summary>Live signal kind.</summary>
    [SerializeOrder(0)]
    public ChannelLiveSignalKind Kind { get; set; }

    /// <summary>Channel account id.</summary>
    [SerializeOrder(1)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Conversation id when associated with a mapped conversation, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(2)]
    public Guid ConversationId { get; set; }

    /// <summary>Short summary code describing the signal.</summary>
    [SerializeOrder(3)]
    public string SummaryCode { get; set; } = string.Empty;

    /// <summary>Unix timestamp in milliseconds when the signal occurred.</summary>
    [SerializeOrder(4)]
    public long OccurredAtUnixMs { get; set; }
}
