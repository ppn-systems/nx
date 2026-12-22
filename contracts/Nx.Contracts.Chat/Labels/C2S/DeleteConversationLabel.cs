// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Labels.C2S;

/// <summary>
/// Deletes a personal conversation label owned by the authenticated member.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DeleteConversationLabel : PacketBase<DeleteConversationLabel>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.DeleteConversationLabel;

    /// <summary>Identifier of the label to delete.</summary>
    [SerializeOrder(0)]
    public Guid LabelId { get; set; }
}
