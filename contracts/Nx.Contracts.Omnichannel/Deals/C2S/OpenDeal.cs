// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Deals.C2S;

/// <summary>
/// Opens a deal for a contact at the first step of a pipeline.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OpenDeal : PacketBase<OpenDeal>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.OpenDeal;

    /// <summary>Contact identifier.</summary>
    [SerializeOrder(0)]
    public Guid ContactId { get; set; }

    /// <summary>
    /// Conversation of the contact the deal begins on; its channel account is kept. <see cref="Guid.Empty"/> names the
    /// contact alone: its newest direct conversation is taken, and none for a contact without a conversation.
    /// </summary>
    [SerializeOrder(1)]
    public Guid ConversationId { get; set; }

    /// <summary>Pipeline the deal begins in; <see cref="Guid.Empty"/> = the default one.</summary>
    [SerializeOrder(2)]
    public Guid PipelineId { get; set; }
}
