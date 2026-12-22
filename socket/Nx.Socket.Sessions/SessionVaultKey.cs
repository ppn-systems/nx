// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.Socket.Sessions;

/// <summary>Identifies one stored session: server key, organization slug and member.</summary>
/// <param name="ServerPublicKeyHex">Pinned server X25519 key (lower-case hex).</param>
/// <param name="OrganizationSlug">Organization slug (lower-case).</param>
/// <param name="MemberId">Member id.</param>
public readonly record struct SessionVaultKey(string ServerPublicKeyHex, string OrganizationSlug, Guid MemberId)
{
    /// <summary>Creates a normalized key (trimmed, invariant lower-case).</summary>
    public static SessionVaultKey Create(string serverPublicKeyHex, string organizationSlug, Guid memberId)
        => new(
            (serverPublicKeyHex ?? string.Empty).Trim().ToLower(CultureInfo.InvariantCulture),
            (organizationSlug ?? string.Empty).Trim().ToLower(CultureInfo.InvariantCulture),
            memberId);
}
