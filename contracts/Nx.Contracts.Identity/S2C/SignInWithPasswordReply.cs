// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.S2C;

/// <summary>
/// Reply to <see cref="C2S.SignInWithPassword"/> carrying the session token and effective RBAC permissions.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SignInWithPasswordReply : PacketBase<SignInWithPasswordReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SignInWithPasswordReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Coarse failure classification when <see cref="Status"/> is not <see cref="OpStatus.Ok"/>.</summary>
    [SerializeOrder(1)]
    public IdentityAuthFailure Failure { get; set; }

    /// <summary>Opaque per-device session token prefixed with <c>nxs_</c>.</summary>
    [SerializeOrder(2)]
    public string SessionToken { get; set; } = string.Empty;

    /// <summary>Authenticated organization identifier.</summary>
    [SerializeOrder(3)]
    public Guid OrganizationId { get; set; }

    /// <summary>Authenticated member identifier.</summary>
    [SerializeOrder(4)]
    public Guid MemberId { get; set; }

    /// <summary>Created or replaced device session identifier.</summary>
    [SerializeOrder(5)]
    public Guid DeviceSessionId { get; set; }

    /// <summary>Member display name.</summary>
    [SerializeOrder(6)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Summary legacy organization role for compatibility.</summary>
    [SerializeOrder(7)]
    public OrganizationRoleWire Role { get; set; }

    /// <summary>Summary legacy organization capability flags for compatibility.</summary>
    [SerializeOrder(8)]
    public OrganizationCapabilitiesWire Capabilities { get; set; }

    /// <summary>Assigned RBAC role slugs for this member.</summary>
    [SerializeOrder(9)]
    public string[] RoleSlugs { get; set; } = [];

    /// <summary>Flattened effective RBAC permission nodes for UI gating.</summary>
    [SerializeOrder(10)]
    public string[] EffectivePermissions { get; set; } = [];

    /// <summary>True when the member must change their temporary password.</summary>
    [SerializeOrder(11)]
    public bool MustChangePassword { get; set; }

    /// <summary>Optional home node WebSocket URL.</summary>
    [SerializeOrder(12)]
    public string HomeNodeWebSocketUrl { get; set; } = string.Empty;
}
