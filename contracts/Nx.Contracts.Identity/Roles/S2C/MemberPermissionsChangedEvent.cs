// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Roles.S2C;

/// <summary>
/// Unsolicited server push updating a connected member's live RBAC permissions after role changes.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class MemberPermissionsChangedEvent : PacketBase<MemberPermissionsChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.MemberPermissionsChangedEvent;

    /// <summary>Updated assigned role slugs.</summary>
    [SerializeOrder(0)]
    public string[] RoleSlugs { get; set; } = [];

    /// <summary>Updated flattened effective permission nodes.</summary>
    [SerializeOrder(1)]
    public string[] EffectivePermissions { get; set; } = [];

    /// <summary>New monotonic permission epoch.</summary>
    [SerializeOrder(2)]
    public int PermissionEpoch { get; set; }

    /// <summary>Server-computed organization Admin/Owner flag for the updated permissions.</summary>
    [SerializeOrder(3)]
    public bool IsOrganizationAdmin { get; set; }
}
