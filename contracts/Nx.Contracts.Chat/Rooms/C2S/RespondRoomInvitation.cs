// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Rooms.C2S;

/// <summary>
/// Accepts or declines a pending group or channel invitation.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RespondRoomInvitation : PacketBase<RespondRoomInvitation>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.RespondRoomInvitation;

    /// <summary>Identifier of the pending room invitation.</summary>
    [SerializeOrder(0)]
    public Guid InvitationId { get; set; }

    /// <summary>True to accept and join the group; false to decline.</summary>
    [SerializeOrder(1)]
    public bool Accept { get; set; }
}
