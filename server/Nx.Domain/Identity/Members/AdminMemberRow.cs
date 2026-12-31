// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;

namespace Nx.Domain.Identity.Members;

/// <summary>
/// Read model of one member as shown in the organization administration list
/// (any status, with role slugs and the live session count).
/// </summary>
public sealed record AdminMemberRow
{
    /// <summary>Member identifier.</summary>
    public required MemberId Id { get; init; }

    /// <summary>Display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Normalized email address, or <see langword="null"/>.</summary>
    public string? EmailNormalized { get; init; }

    /// <summary>Lifecycle status.</summary>
    public required MemberStatus Status { get; init; }

    /// <summary>True while the member must rotate a temporary password.</summary>
    public bool MustChangePassword { get; init; }

    /// <summary>The currently effective (non-expired) assigned roles, highest priority first.</summary>
    public IReadOnlyList<MemberRoleGrant> RoleGrants { get; init; } = [];

    /// <summary>
    /// Coarse last-seen timestamp (UTC): the later of the last password sign-in and the newest use of a device session.
    /// </summary>
    public DateTimeOffset? LastSeenAt { get; init; }

    /// <summary>Creation timestamp (UTC).</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Number of non-revoked, non-expired device sessions.</summary>
    public int ActiveSessionCount { get; init; }
}
