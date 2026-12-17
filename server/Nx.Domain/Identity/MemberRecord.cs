// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity;

/// <summary>
/// Organization-scoped member account record.
/// </summary>
public sealed record MemberRecord
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Member identifier.</summary>
    public required MemberId Id { get; init; }

    /// <summary>Display name shown in chat.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Normalized email address.</summary>
    public string? EmailNormalized { get; init; }

    /// <summary>Encoded PBKDF2 password hash (<c>nxp1$...</c>), or <see langword="null"/> for OIDC-only members.</summary>
    public string? PasswordHash { get; init; }

    /// <summary>True when the member must rotate their temporary password on next sign-in.</summary>
    public bool MustChangePassword { get; init; }

    /// <summary>Monotonic RBAC permission epoch bumped when this member's roles change.</summary>
    public int PermissionEpoch { get; init; } = 1;

    /// <summary>Coarse organization role.</summary>
    public required OrganizationRole Role { get; init; }

    /// <summary>Capability add-ons granted to this member.</summary>
    public OrganizationCapabilities Capabilities { get; init; }

    /// <summary>Provisioning lifecycle status.</summary>
    public required MemberStatus Status { get; init; }

    /// <summary>Coarse last-seen timestamp (UTC).</summary>
    public DateTimeOffset? LastSeenAt { get; init; }

    /// <summary>Creation timestamp (UTC).</summary>
    public DateTimeOffset CreatedAt { get; init; }
}
