// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Announcements.S2C;

/// <summary>Reply to <see cref="C2S.ListAnnouncements"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListAnnouncementsReply : PacketBase<ListAnnouncementsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ListAnnouncementsReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>One page, latest end first.</summary>
    [SerializeOrder(1)]
    public AdminAnnouncementWire[] Announcements { get; set; } = [];

    /// <summary>Whether an older page exists.</summary>
    [SerializeOrder(2)]
    public bool HasMore { get; set; }
}
