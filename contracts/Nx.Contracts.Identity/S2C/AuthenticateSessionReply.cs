// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.S2C;

/// <summary>
/// Reply to <see cref="C2S.AuthenticateSession"/> carrying the rotated session token and authenticated principal.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AuthenticateSessionReply : PacketBase<AuthenticateSessionReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.AuthenticateSessionReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Coarse failure classification when <see cref="Status"/> is not <see cref="OpStatus.Ok"/>.</summary>
    [SerializeOrder(1)]
    public IdentityAuthFailure Failure { get; set; }

    /// <summary>Newly rotated opaque device session token (<c>nxs_...</c>).</summary>
    [SerializeOrder(2)]
    public string RotatedSessionToken { get; set; } = string.Empty;

    /// <summary>Authenticated organization identifier.</summary>
    [SerializeOrder(3)]
    public Guid OrganizationId { get; set; }

    /// <summary>Authenticated member identifier inside <see cref="OrganizationId"/>.</summary>
    [SerializeOrder(4)]
    public Guid MemberId { get; set; }

    /// <summary>Authenticated device session identifier.</summary>
    [SerializeOrder(5)]
    public Guid DeviceSessionId { get; set; }

    /// <summary>Member display name.</summary>
    [SerializeOrder(6)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Member organization role.</summary>
    [SerializeOrder(7)]
    public OrganizationRole Role { get; set; }

    /// <summary>Member organization capability flags.</summary>
    [SerializeOrder(8)]
    public OrganizationCapabilities Capabilities { get; set; }

    /// <summary>Assigned RBAC role slugs for this member (empty on failure).</summary>
    [SerializeOrder(9)]
    public string[] RoleSlugs { get; set; } = [];

    /// <summary>Flattened effective RBAC permission nodes for UI gating (empty on failure).</summary>
    [SerializeOrder(10)]
    public string[] EffectivePermissions { get; set; } = [];
}
