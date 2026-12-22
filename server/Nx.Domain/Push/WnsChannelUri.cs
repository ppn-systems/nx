// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Push;

/// <summary>SSRF guard for WNS channel URIs: only <c>https</c> hosts under <c>notify.windows.com</c> are accepted.</summary>
public static class WnsChannelUri
{
    private const string AllowedHostSuffix = ".notify.windows.com";

    /// <summary>Returns <see langword="true"/> when <paramref name="channelUri"/> is an <c>https</c> URI whose host ends with <c>.notify.windows.com</c>.</summary>
    public static bool IsValid(string? channelUri)
    {
        if (string.IsNullOrWhiteSpace(channelUri)
            || !Uri.TryCreate(channelUri, UriKind.Absolute, out Uri? uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        string host = uri.IdnHost;
        return host.Length > AllowedHostSuffix.Length
            && host.EndsWith(AllowedHostSuffix, StringComparison.OrdinalIgnoreCase);
    }
}
