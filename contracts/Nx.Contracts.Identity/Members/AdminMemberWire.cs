// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Identity.Roles;

namespace Nx.Contracts.Identity.Members;

/// <summary>
/// Packable wire form of one member as shown in the organization administration list.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AdminMemberWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static AdminMemberWire Create() => new();

    /// <summary>Member identifier.</summary>
    [SerializeOrder(0)]
    public Guid MemberId { get; set; }

    /// <summary>Display name.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Normalized email, or empty.</summary>
    [SerializeOrder(2)]
    public string Email { get; set; } = string.Empty;

    /// <summary>Lifecycle status.</summary>
    [SerializeOrder(3)]
    public MemberStatus Status { get; set; }

    /// <summary>True while the member must rotate a temporary password.</summary>
    [SerializeOrder(4)]
    public bool MustChangePassword { get; set; }

    /// <summary>The currently assigned roles, each with its expiry.</summary>
    [SerializeOrder(5)]
    public RoleGrantWire[] RoleGrants { get; set; } = [];

    /// <summary>
    /// Last seen as Unix milliseconds (UTC), or <c>0</c>: the later of the last password sign-in and the newest use of a
    /// device session.
    /// </summary>
    [SerializeOrder(6)]
    public long LastSeenAtUnixMs { get; set; }

    /// <summary>Creation time as Unix milliseconds (UTC).</summary>
    [SerializeOrder(7)]
    public long CreatedAtUnixMs { get; set; }

    /// <summary>Number of non-revoked, non-expired device sessions.</summary>
    [SerializeOrder(8)]
    public int ActiveSessionCount { get; set; }
}
