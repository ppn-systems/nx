// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Abstractions.Identity.Members;

/// <summary>
/// Command for an authenticated member to change their own password.
/// </summary>
public sealed record ChangeOwnPasswordCommand
{
    /// <summary>Current password (required when the member already has a password).</summary>
    public required string CurrentPassword { get; init; }

    /// <summary>New password.</summary>
    public required string NewPassword { get; init; }

    /// <summary>True to revoke all other active device sessions.</summary>
    public bool RevokeOtherSessions { get; init; }
}
