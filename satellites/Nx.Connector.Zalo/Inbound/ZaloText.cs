// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Text;

namespace Nx.Connector.Zalo.Inbound;

/// <summary>Makes a text the provider gave storable: a poll's question or options, the greeting of a friend request.</summary>
internal static class ZaloText
{
    /// <summary>
    /// Replaces control characters (PostgreSQL refuses U+0000) and unpaired surrogates, trims, and cuts to
    /// <paramref name="maxLength"/> UTF-16 code units without splitting a surrogate pair.
    /// </summary>
    public static string Clean(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        StringBuilder builder = new(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                _ = builder.Append(c).Append(value[++i]);
            }
            else
            {
                _ = builder.Append(char.IsControl(c) || char.IsSurrogate(c) ? ' ' : c);
            }
        }

        string cleaned = builder.ToString().Trim();
        if (cleaned.Length <= maxLength)
        {
            return cleaned;
        }

        int cut = char.IsHighSurrogate(cleaned[maxLength - 1]) ? maxLength - 1 : maxLength;
        return cleaned[..cut].TrimEnd();
    }
}
