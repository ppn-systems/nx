// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Announcements.C2S;

/// <summary>Request ending an active announcement now. Replies with <c>MutationResult</c>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class EndAnnouncement : PacketBase<EndAnnouncement>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.EndAnnouncement;

    /// <summary>Announcement identifier.</summary>
    [SerializeOrder(0)]
    public Guid AnnouncementId { get; set; }
}
