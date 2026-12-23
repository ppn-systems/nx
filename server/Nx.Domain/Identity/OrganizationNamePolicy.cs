// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;

namespace Nx.Domain.Identity;

/// <summary>Rules for the display name of an organization.</summary>
public static class OrganizationNamePolicy
{
    /// <summary>Longest name, in UTF-16 code units, after trimming.</summary>
    public const int MaxLength = 120;

    /// <summary>
    /// Trims <paramref name="raw"/> and accepts 1 to <see cref="MaxLength"/> code units without control characters or
    /// unpaired surrogates.
    /// </summary>
    public static bool TryNormalize(string? raw, [NotNullWhen(true)] out string? name)
    {
        name = null;
        string trimmed = raw?.Trim() ?? string.Empty;
        if (trimmed.Length is 0 or > MaxLength)
        {
            return false;
        }

        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (char.IsControl(c))
            {
                return false;
            }

            if (char.IsSurrogate(c))
            {
                if (i + 1 >= trimmed.Length || !char.IsSurrogatePair(c, trimmed[i + 1]))
                {
                    return false;
                }

                i++;
            }
        }

        name = trimmed;
        return true;
    }
}
