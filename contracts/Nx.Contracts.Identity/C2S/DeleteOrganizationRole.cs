// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.C2S;

/// <summary>
/// Organization-admin request deleting a organization (non-system) RBAC role by slug.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DeleteOrganizationRole : PacketBase<DeleteOrganizationRole>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.DeleteOrganizationRole;

    /// <summary>Canonical lowercase slug of the organization role to delete.</summary>
    [SerializeOrder(0)]
    public string Slug { get; set; } = string.Empty;
}
