// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.C2S;

/// <summary>
/// Organization-admin request replacing the RBAC roles assigned to a member in the same organization.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetMemberRoles : PacketBase<SetMemberRoles>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SetMemberRoles;

    /// <summary>Target member identifier.</summary>
    [SerializeOrder(0)]
    public Guid TargetMemberId { get; set; }

    /// <summary>Canonical lowercase role slugs to assign.</summary>
    [SerializeOrder(1)]
    public string[] RoleSlugs { get; set; } = [];

    /// <summary>
    /// Optional parallel UTC Unix-millisecond expirations for <see cref="RoleSlugs"/>
    /// (empty = all permanent; otherwise length matches <see cref="RoleSlugs"/> with <c>0</c> = permanent).
    /// </summary>
    [SerializeOrder(2)]
    public long[] RoleExpiresAtUnixMs { get; set; } = [];
}
