// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Labels.S2C;

/// <summary>
/// Unsolicited server push synchronizing updated personal conversation labels across a member's devices.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ConversationLabelsChangedEvent : PacketBase<ConversationLabelsChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.ConversationLabelsChangedEvent;

    /// <summary>Current snapshot of the member's personal conversation labels.</summary>
    [SerializeOrder(0)]
    public ConversationLabelWire[] Labels { get; set; } = [];
}
