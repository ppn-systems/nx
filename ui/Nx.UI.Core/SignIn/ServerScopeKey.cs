// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Text;

namespace Nx.UI.Core.Models;

/// <summary>
/// Computes the deterministic per-(server, organization, member) isolation key used for storage and secure-store prefixes.
/// </summary>
public static class ServerScopeKey
{
    private const ulong FnvOffsetBasis64 = 14695981039346656037UL;
    private const ulong FnvPrime64 = 1099511628211UL;

    /// <summary>
    /// Computes a deterministic 16-character lowercase hex isolation key from <c>serverId|organizationId|memberId</c>.
    /// Never embeds display names or email addresses in local paths.
    /// </summary>
    public static string Compute(string serverId, Guid organizationId, Guid memberId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverId);
        string input = string.Create(
            CultureInfo.InvariantCulture,
            $"{serverId.Trim()}|{organizationId:D}|{memberId:D}");

        byte[] bytes = Encoding.UTF8.GetBytes(input);
        ulong hash = FnvOffsetBasis64;
        foreach (byte value in bytes)
        {
            hash ^= value;
            hash *= FnvPrime64;
        }

        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }
}
