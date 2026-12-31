// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Omnichannel.Capabilities;

namespace Nx.Domain.Omnichannel.Accounts;

/// <summary>Pure format rules for a pasted external account id, access token and display name.</summary>
public static class AccessTokenCredentials
{
    /// <summary>Maximum external account id length.</summary>
    public const int MaxExternalAccountIdLength = 32;

    /// <summary>Maximum access token length.</summary>
    public const int MaxTokenLength = 512;

    /// <summary>Maximum display name length.</summary>
    public const int MaxDisplayNameLength = 100;

    /// <summary>
    /// Returns whether <paramref name="value"/> is 1..32 characters in <paramref name="format"/>. Control characters are
    /// refused in every format; an undefined format refuses everything.
    /// </summary>
    public static bool IsValidExternalAccountId(string? value, ExternalAccountIdFormat format)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaxExternalAccountIdLength)
        {
            return false;
        }

        foreach (char c in value)
        {
            bool ok = format switch
            {
                ExternalAccountIdFormat.Any => !char.IsControl(c),
                ExternalAccountIdFormat.Digits => c is >= '0' and <= '9',
                _ => false,
            };
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns whether <paramref name="value"/> is 1..512 characters of ASCII letters, digits and <c>. _ ~ -</c>.</summary>
    public static bool IsValidToken(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaxTokenLength)
        {
            return false;
        }

        foreach (char c in value)
        {
            bool ok = c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '_' or '~' or '-';
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Trims the name and checks it is 1..100 characters without control characters.</summary>
    public static bool TryNormalizeDisplayName(string? value, out string name)
    {
        name = string.Empty;
        string trimmed = (value ?? string.Empty).Trim();
        if (trimmed.Length is 0 or > MaxDisplayNameLength)
        {
            return false;
        }

        foreach (char c in trimmed)
        {
            if (char.IsControl(c))
            {
                return false;
            }
        }

        name = trimmed;
        return true;
    }
}
