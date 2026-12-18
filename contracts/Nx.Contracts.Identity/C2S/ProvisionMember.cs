// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.C2S;

/// <summary>
/// Organization-admin request pre-provisioning a member account with optional initial password and RBAC roles.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ProvisionMember : PacketBase<ProvisionMember>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ProvisionMember;

    /// <summary>Member email address.</summary>
    [SerializeOrder(0)]
    public string Email { get; set; } = string.Empty;

    /// <summary>Member display name.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Initial temporary password; required and validated by <c>IdentityValidationPolicy.IsValidPassword</c>.</summary>
    [SerializeOrder(2)]
    public string InitialPassword { get; set; } = string.Empty;

    /// <summary>True to require password rotation after first sign-in.</summary>
    [SerializeOrder(3)]
    public bool MustChangePassword { get; set; }

    /// <summary>Assigned RBAC role slugs (defaults to <c>member</c> if empty).</summary>
    [SerializeOrder(4)]
    public string[] RoleSlugs { get; set; } = [];

    /// <summary>
    /// Optional parallel UTC Unix-millisecond expirations for <see cref="RoleSlugs"/>
    /// (empty = all permanent; otherwise length matches <see cref="RoleSlugs"/> with <c>0</c> = permanent).
    /// </summary>
    [SerializeOrder(5)]
    public long[] RoleExpiresAtUnixMs { get; set; } = [];
}
