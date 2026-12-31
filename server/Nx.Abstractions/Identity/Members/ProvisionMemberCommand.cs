// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Abstractions.Identity.Members;

/// <summary>
/// Command to pre-provision a member account inside the caller's organization.
/// </summary>
public sealed record ProvisionMemberCommand
{
    /// <summary>Email address of the member being provisioned.</summary>
    public required string Email { get; init; }

    /// <summary>Display name of the member.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Initial temporary password; required and validated by <c>IdentityValidationPolicy.IsValidPassword</c>.</summary>
    public string InitialPassword { get; init; } = string.Empty;

    /// <summary>True to require password rotation on first login.</summary>
    public bool MustChangePassword { get; init; }

    /// <summary>RBAC role slugs to assign (defaults to <c>member</c>).</summary>
    public IReadOnlyList<string> RoleSlugs { get; init; } = [];

    /// <summary>Optional parallel UTC expiration timestamps for <see cref="RoleSlugs"/> (<see langword="null"/> = permanent).</summary>
    public IReadOnlyList<DateTimeOffset?> RoleExpiresAtUtc { get; init; } = [];
}
