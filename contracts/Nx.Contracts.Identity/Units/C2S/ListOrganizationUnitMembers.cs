// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Units.C2S;

/// <summary>Organization-admin request listing the members assigned to a unit.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListOrganizationUnitMembers : PacketBase<ListOrganizationUnitMembers>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ListOrganizationUnitMembers;

    /// <summary>Unit identifier.</summary>
    [SerializeOrder(0)]
    public Guid UnitId { get; set; }
}
