// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Omnichannel;

/// <summary>Pure format rules for a pasted Facebook Page id, Page access token and display name.</summary>
public static class FacebookPageCredentials
{
    /// <summary>Maximum Page id length.</summary>
    public const int MaxPageIdLength = 32;

    /// <summary>Maximum Page access token length.</summary>
    public const int MaxTokenLength = 512;

    /// <summary>Maximum display name length.</summary>
    public const int MaxDisplayNameLength = 100;

    /// <summary>Returns whether <paramref name="value"/> is 1..32 ASCII digits.</summary>
    public static bool IsValidPageId(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaxPageIdLength)
        {
            return false;
        }

        foreach (char c in value)
        {
            if (c is < '0' or > '9')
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
