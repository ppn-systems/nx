// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Contacts.S2C;

/// <summary>
/// Reply to <see cref="C2S.SyncContacts"/> carrying friends, pending requests, group invitations, and privacy flag.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SyncContactsReply : PacketBase<SyncContactsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SyncContactsReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Whether non-friend organization colleagues may send 1-1 direct messages to the caller.</summary>
    [SerializeOrder(1)]
    public bool AllowStrangerMessages { get; set; } = true;

    /// <summary>Accepted intra-organization friends.</summary>
    [SerializeOrder(2)]
    public FriendContactWire[] Friends { get; set; } = [];

    /// <summary>Pending incoming friend requests.</summary>
    [SerializeOrder(3)]
    public FriendRequestWire[] IncomingRequests { get; set; } = [];

    /// <summary>Pending outgoing friend requests.</summary>
    [SerializeOrder(4)]
    public FriendRequestWire[] OutgoingRequests { get; set; } = [];

    /// <summary>Pending group or channel invitations.</summary>
    [SerializeOrder(5)]
    public RoomInvitationWire[] RoomInvitations { get; set; } = [];
}
