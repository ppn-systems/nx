// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Buffers;
using System.Text;
using Nx.Contracts.Omnichannel.Proxies;

namespace Nx.Domain.Omnichannel.Accounts;

/// <summary>Limits and shape rules of egress proxies.</summary>
public static class EgressProxyRules
{
    /// <summary>Proxies per organization.</summary>
    public const int MaxPerOrganization = 100;

    /// <summary>Longest name after trimming.</summary>
    public const int MaxNameLength = 80;

    /// <summary>Longest host name.</summary>
    public const int MaxHostLength = 253;

    /// <summary>Longest user name or password in UTF-8 bytes (the SOCKS5 limit).</summary>
    public const int MaxCredentialBytes = 255;

    // Anything that would make the value more than a host: scheme, path, user part, brackets, zone, query.
    private static readonly SearchValues<char> s_hostForbidden = SearchValues.Create("/\\@[]%?# ");

    /// <summary>Trims a name; <see langword="false"/> when it is empty, too long or holds control characters.</summary>
    public static bool TryNormalizeName(string? name, out string normalized)
    {
        normalized = (name ?? string.Empty).Trim();
        return normalized.Length is > 0 and <= MaxNameLength && !HasControl(normalized);
    }

    /// <summary>
    /// Trims and lower-cases a host. Accepts a DNS name or an IP address only: no scheme, path, port, user part, brackets
    /// or zone.
    /// </summary>
    public static bool TryNormalizeHost(string? host, out string normalized)
    {
        normalized = (host ?? string.Empty).Trim().ToLowerInvariant();
        return normalized.Length is > 0 and <= MaxHostLength
            && normalized.AsSpan().IndexOfAny(s_hostForbidden) < 0
            && !HasControl(normalized)
            && Uri.CheckHostName(normalized) is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6;
    }

    /// <summary>
    /// Whether a user name and password can be sent to a proxy of <paramref name="kind"/>: both set, without control
    /// characters, within the byte limit, and for HTTP no colon in the user name (Basic authentication).
    /// </summary>
    public static bool AreValidCredentials(EgressProxyKind kind, string userName, string password)
    {
        ArgumentNullException.ThrowIfNull(userName);
        ArgumentNullException.ThrowIfNull(password);
        return IsValidCredential(userName)
            && IsValidCredential(password)
            && (kind != EgressProxyKind.Http || !userName.Contains(':', StringComparison.Ordinal));
    }

    private static bool IsValidCredential(string value)
        => value.Length > 0 && Encoding.UTF8.GetByteCount(value) <= MaxCredentialBytes && !HasControl(value);

    private static bool HasControl(string value)
    {
        foreach (char c in value)
        {
            if (char.IsControl(c))
            {
                return true;
            }
        }

        return false;
    }
}
