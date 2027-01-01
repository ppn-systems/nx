// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;

namespace Nx.Domain.Identity.Sessions;

/// <summary>
/// Everything session resume reads, taken in one tenant-scoped read-only transaction:
/// the device session row, its organization, its member and the member's permission inputs.
/// </summary>
public sealed record SessionResumeSnapshot
{
    /// <summary>The device session row inside the requested organization.</summary>
    public required DeviceSessionRecord Session { get; init; }

    /// <summary>The organization row, or <see langword="null"/> when it does not exist.</summary>
    public OrganizationRecord? Organization { get; init; }

    /// <summary>The session owner's member row, or <see langword="null"/> when it does not exist.</summary>
    public MemberRecord? Member { get; init; }

    /// <summary>The member's permission inputs; both lists are empty when <see cref="Member"/> is <see langword="null"/>.</summary>
    public required MemberPermissionInputs Permissions { get; init; }
}
