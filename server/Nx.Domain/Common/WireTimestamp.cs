// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Common;

/// <summary>Validates client-supplied Unix-millisecond timestamps before they reach <see cref="DateTimeOffset"/>.</summary>
public static class WireTimestamp
{
    /// <summary>Largest Unix millisecond value <see cref="DateTimeOffset"/> can represent (9999-12-31T23:59:59.999Z).</summary>
    public const long MaxUnixMs = 253_402_300_799_999L;

    /// <summary>
    /// Converts an optional wire timestamp: <c>0</c> means unset, <c>1..<see cref="MaxUnixMs"/></c> is a UTC instant.
    /// Negative or above-range values are rejected. Never throws.
    /// </summary>
    /// <param name="unixMs">Wire value in Unix milliseconds.</param>
    /// <param name="value">The converted instant, or <see langword="null"/> when unset or rejected.</param>
    /// <returns><see langword="true"/> when the value is acceptable.</returns>
    public static bool TryFromOptionalUnixMs(long unixMs, out DateTimeOffset? value)
    {
        if (unixMs == 0)
        {
            value = null;
            return true;
        }

        if (unixMs < 0 || unixMs > MaxUnixMs)
        {
            value = null;
            return false;
        }

        value = DateTimeOffset.FromUnixTimeMilliseconds(unixMs);
        return true;
    }
}
