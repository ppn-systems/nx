// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Announcements.C2S;

/// <summary>Request listing every announcement of the organization, latest end first. Replies with <c>ListAnnouncementsReply</c>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListAnnouncements : PacketBase<ListAnnouncements>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ListAnnouncements;

    /// <summary>End of the last row of the previous page, or 0 for the first page.</summary>
    [SerializeOrder(0)]
    public long BeforeEndsAtUnixMs { get; set; }

    /// <summary>Id of the last row of the previous page, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(1)]
    public Guid BeforeAnnouncementId { get; set; }
}
