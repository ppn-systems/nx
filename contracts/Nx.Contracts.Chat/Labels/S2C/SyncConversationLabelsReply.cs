// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Labels.S2C;

/// <summary>
/// Reply to <see cref="C2S.SyncConversationLabels"/> carrying the member's personal conversation labels.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SyncConversationLabelsReply : PacketBase<SyncConversationLabelsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SyncConversationLabelsReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Personal conversation labels owned by the authenticated member.</summary>
    [SerializeOrder(1)]
    public ConversationLabelWire[] Labels { get; set; } = [];
}
