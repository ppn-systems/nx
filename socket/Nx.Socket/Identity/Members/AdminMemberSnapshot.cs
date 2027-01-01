// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;

namespace Nx.Socket.Identity.Members;

/// <summary>
/// Immutable administrative member row returned by <c>ListMembersForAdmin</c>. <paramref name="LastSeenAtUnixMs"/> is the
/// later of the last password sign-in and the newest use of a device session, or 0.
/// </summary>
public sealed record AdminMemberSnapshot(
    Guid MemberId,
    string DisplayName,
    string Email,
    MemberStatus Status,
    bool MustChangePassword,
    IReadOnlyList<RoleGrantWire> RoleGrants,
    long LastSeenAtUnixMs,
    long CreatedAtUnixMs,
    int ActiveSessionCount)
{
    /// <summary>Gets the slugs of the assigned roles.</summary>
    public IReadOnlyList<string> RoleSlugs => [.. this.RoleGrants.Select(static g => g.Slug)];
}
