// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Domain.Identity.Members;

namespace Nx.Domain.Identity.Roles;

/// <summary>A role a member holds, by slug, with the instant it ends.</summary>
/// <param name="Slug">Role slug.</param>
/// <param name="ExpiresAtUtc">When the grant ends; <see langword="null"/> for a permanent one.</param>
public sealed record MemberRoleGrant(string Slug, DateTimeOffset? ExpiresAtUtc)
{
    /// <summary>Returns <see langword="true"/> when this grant is live at <paramref name="nowUtc"/>.</summary>
    public bool IsLiveAt(DateTimeOffset nowUtc)
        => this.ExpiresAtUtc is null || this.ExpiresAtUtc > nowUtc;

    /// <summary>
    /// Returns whether two lists hold the same grants at <paramref name="nowUtc"/>. A grant that has ended counts in
    /// neither list, and instants are compared to the millisecond, the precision of the wire.
    /// </summary>
    public static bool HoldSameLiveGrants(
        IReadOnlyList<MemberRoleGrant> first,
        IReadOnlyList<MemberRoleGrant> second,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        return LiveKeys(first, nowUtc).SetEquals(LiveKeys(second, nowUtc));
    }

    private static HashSet<(string Slug, long ExpiresAtUnixMs)> LiveKeys(IReadOnlyList<MemberRoleGrant> grants, DateTimeOffset nowUtc)
    {
        HashSet<(string, long)> keys = [];
        for (int i = 0; i < grants.Count; i++)
        {
            MemberRoleGrant grant = grants[i];
            if (grant.IsLiveAt(nowUtc))
            {
                _ = keys.Add((IdentityValidationPolicy.NormalizeSlug(grant.Slug), grant.ExpiresAtUtc?.ToUnixTimeMilliseconds() ?? 0));
            }
        }

        return keys;
    }
}
