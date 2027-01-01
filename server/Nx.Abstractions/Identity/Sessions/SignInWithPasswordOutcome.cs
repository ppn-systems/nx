// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;

namespace Nx.Abstractions.Identity.Sessions;

/// <summary>
/// Result of signing in with organization slug, email, and password.
/// </summary>
public sealed record SignInWithPasswordOutcome
{
    /// <summary>Whether sign-in succeeded.</summary>
    public bool Succeeded { get; init; }

    /// <summary>Failure reason when <see cref="Succeeded"/> is <see langword="false"/>.</summary>
    public IdentityAuthFailure Failure { get; init; }

    /// <summary>Whether the server should disconnect the connection due to repeated failed attempts.</summary>
    public bool ShouldDisconnect { get; init; }

    /// <summary>Issued opaque <c>nxs_</c> device session token.</summary>
    public string SessionToken { get; init; } = string.Empty;

    /// <summary>Authenticated organization identifier.</summary>
    public OrganizationId OrganizationId { get; init; }

    /// <summary>Authenticated member identifier.</summary>
    public MemberId MemberId { get; init; }

    /// <summary>Issued device session identifier.</summary>
    public DeviceSessionId DeviceSessionId { get; init; }

    /// <summary>Client device identifier.</summary>
    public Guid DeviceId { get; init; }

    /// <summary>Member display name.</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>Display name of the organization.</summary>
    public string OrganizationName { get; init; } = string.Empty;

    /// <summary>Storage object of the organization logo, or <see langword="null"/> when there is none.</summary>
    public StorageObjectId? OrganizationLogoObjectId { get; init; }

    /// <summary>Summary organization role.</summary>
    public OrganizationRole Role { get; init; }

    /// <summary>Summary organization capabilities.</summary>
    public OrganizationCapabilities Capabilities { get; init; }

    /// <summary>Compiled O(1) RBAC permissions for this member.</summary>
    public EffectivePermissionSet Permissions { get; init; } = EffectivePermissionSet.Empty;

    /// <summary>True when the member must change their temporary password.</summary>
    public bool MustChangePassword { get; init; }

    /// <summary>Monotonic revocation epoch of the session.</summary>
    public int RevocationEpoch { get; init; }

    /// <summary>Optional home node WebSocket URL.</summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Application outcome carries home node WebSocket URL.")]
    public string HomeWebSocketUrl { get; init; } = string.Empty;
}
