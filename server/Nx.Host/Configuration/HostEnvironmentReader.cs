// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.Host.Configuration;

/// <summary>
/// Reads the typed settings of the Host. Null, empty and white space are absent and give the fallback; any other value that
/// cannot be read stops the start with an error that names the variable and what is allowed, never the value.
/// </summary>
internal static class HostEnvironmentReader
{
    /// <summary>Reads <c>true</c> or <c>false</c> in any letter case.</summary>
    /// <exception cref="InvalidOperationException">The value is neither.</exception>
    internal static bool ReadBool(string? raw, string variable, bool fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        return bool.TryParse(raw.Trim(), out bool value)
            ? value
            : throw new InvalidOperationException($"Invalid {variable}: must be true or false.");
    }

    /// <summary>Reads an integer from <paramref name="minimum"/> to <paramref name="maximum"/>.</summary>
    /// <exception cref="InvalidOperationException">The value is not an integer in that range.</exception>
    internal static int ReadInt(string? raw, string variable, int fallback, int minimum, int maximum)
        => (int)ReadLong(raw, variable, fallback, minimum, maximum);

    /// <summary>
    /// Reads an integer from <paramref name="minimum"/> to <paramref name="maximum"/>. White space around it is allowed; a sign
    /// only where <paramref name="styles"/> allows one.
    /// </summary>
    /// <exception cref="InvalidOperationException">The value is not an integer in that range.</exception>
    internal static long ReadLong(string? raw, string variable, long fallback, long minimum, long maximum, NumberStyles styles = NumberStyles.Integer)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        return long.TryParse(raw.Trim(), styles, CultureInfo.InvariantCulture, out long value) && value >= minimum && value <= maximum
            ? value
            : throw new InvalidOperationException(
                $"Invalid {variable}: must be an integer from {minimum.ToString(CultureInfo.InvariantCulture)} to {maximum.ToString(CultureInfo.InvariantCulture)}.");
    }
}
