// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;

namespace Nx.Abstractions.Identity.Sessions;

/// <summary>
/// Result of authenticating an existing <c>nxs_</c> device session token.
/// </summary>
public sealed record AuthenticateSessionOutcome
{
    /// <summary>Whether session authentication succeeded.</summary>
    public bool Succeeded { get; init; }

    /// <summary>Failure reason when <see cref="Succeeded"/> is <see langword="false"/>.</summary>
    public IdentityAuthFailure Failure { get; init; }

    /// <summary>Active or newly rotated <c>nxs_</c> token.</summary>
    public string RotatedSessionToken { get; init; } = string.Empty;

    /// <summary>Authenticated organization identifier.</summary>
    public OrganizationId OrganizationId { get; init; }

    /// <summary>Authenticated member identifier.</summary>
    public MemberId MemberId { get; init; }

    /// <summary>Authenticated device session identifier.</summary>
    public DeviceSessionId DeviceSessionId { get; init; }

    /// <summary>Client device identifier.</summary>
    public Guid DeviceId { get; init; }

    /// <summary>Member display name.</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>Display name of the organization.</summary>
    public string OrganizationName { get; init; } = string.Empty;

    /// <summary>Storage object of the organization logo, or <see langword="null"/> when there is none.</summary>
    public StorageObjectId? OrganizationLogoObjectId { get; init; }

    /// <summary>Member organization role.</summary>
    public OrganizationRole Role { get; init; }

    /// <summary>Member capability flags.</summary>
    public OrganizationCapabilities Capabilities { get; init; }

    /// <summary>Compiled O(1) RBAC permissions for the member.</summary>
    public EffectivePermissionSet Permissions { get; init; } = EffectivePermissionSet.Empty;

    /// <summary>Monotonic revocation epoch of the session.</summary>
    public int RevocationEpoch { get; init; }

    /// <summary>Whether the member must change the password before anything else.</summary>
    public bool MustChangePassword { get; init; }
}
