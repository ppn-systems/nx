// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Conversations.S2C;

/// <summary>
/// Reply to <see cref="C2S.GetGroupParticipants"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetGroupParticipantsReply : PacketBase<GetGroupParticipantsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.GetGroupParticipantsReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Group conversation identifier.</summary>
    [SerializeOrder(1)]
    public Guid ConversationId { get; set; }

    /// <summary>Total group member count reported by the provider.</summary>
    [SerializeOrder(2)]
    public int GroupMemberCount { get; set; }

    /// <summary>Whether more participants exist than were returned.</summary>
    [SerializeOrder(3)]
    public bool Truncated { get; set; }

    /// <summary>Participants who have written in the group, newest activity first.</summary>
    [SerializeOrder(4)]
    public GroupParticipantWire[] Participants { get; set; } = [];
}
