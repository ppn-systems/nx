// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Labels.S2C;

/// <summary>
/// Reply to <see cref="C2S.UpsertConversationLabel"/> carrying the persisted label state.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertConversationLabelReply : PacketBase<UpsertConversationLabelReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.UpsertConversationLabelReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Created or updated label payload.</summary>
    [SerializeOrder(1)]
    public ConversationLabelWire Label { get; set; } = ConversationLabelWire.Create();
}
