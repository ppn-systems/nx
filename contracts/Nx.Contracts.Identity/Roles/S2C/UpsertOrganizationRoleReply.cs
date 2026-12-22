// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Roles.S2C;

/// <summary>
/// Reply to <see cref="C2S.UpsertOrganizationRole"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertOrganizationRoleReply : PacketBase<UpsertOrganizationRoleReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.UpsertOrganizationRoleReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Identifier of the created or updated role.</summary>
    [SerializeOrder(1)]
    public Guid RoleId { get; set; }
}
