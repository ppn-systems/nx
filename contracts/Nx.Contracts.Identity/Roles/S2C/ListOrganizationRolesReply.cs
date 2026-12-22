// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Roles.S2C;

/// <summary>
/// Reply to <see cref="C2S.ListOrganizationRoles"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListOrganizationRolesReply : PacketBase<ListOrganizationRolesReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ListOrganizationRolesReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>System and custom role definitions in the organization.</summary>
    [SerializeOrder(1)]
    public OrganizationRoleDefinitionWire[] Roles { get; set; } = [];
}
