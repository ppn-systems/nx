// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Nx.UI.Core.Models;

/// <summary>
/// Computes the deterministic per-(server, organization, member) isolation key used for storage and secure-store prefixes.
/// </summary>
public static class ServerScopeKey
{
    /// <summary>
    /// Computes the first 16 lowercase hex characters of <c>SHA-256(serverId|organizationId|memberId)</c>.
    /// Never embeds display names or email addresses in local paths.
    /// </summary>
    public static string Compute(string serverId, Guid organizationId, Guid memberId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverId);
        string input = string.Create(
            CultureInfo.InvariantCulture,
            $"{serverId.Trim()}|{organizationId:D}|{memberId:D}");
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(hash.AsSpan(0, 8));
    }
}
