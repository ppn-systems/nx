// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.C2S;

/// <summary>
/// Organization-admin request creating or updating a organization RBAC role inside the caller's organization.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertOrganizationRole : PacketBase<UpsertOrganizationRole>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.UpsertOrganizationRole;

    /// <summary>Canonical lowercase role slug.</summary>
    [SerializeOrder(0)]
    public string Slug { get; set; } = string.Empty;

    /// <summary>Display name of the organization role.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Priority rank (must be strictly less than the caller's maximum priority unless Owner).</summary>
    [SerializeOrder(2)]
    public short RolePriority { get; set; }

    /// <summary>Permission nodes granted by this role (subset of caller's permissions).</summary>
    [SerializeOrder(3)]
    public string[] Permissions { get; set; } = [];

    /// <summary>Optional parent role slugs inherited by this role.</summary>
    [SerializeOrder(4)]
    public string[] Inherits { get; set; } = [];
}
