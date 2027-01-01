// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Identity.Members;

/// <summary>
/// Pure domain validation and normalization invariants for organization slugs,
/// member display names, and password minimum requirements.
/// </summary>
public static class IdentityValidationPolicy
{
    /// <summary>Minimum allowed character length for organization and role slugs.</summary>
    public const int MinSlugLength = 2;

    /// <summary>Maximum allowed character length for organization and role slugs.</summary>
    public const int MaxSlugLength = 48;

    /// <summary>Maximum allowed character length for a member display name.</summary>
    public const int MaxDisplayNameLength = 80;

    /// <summary>Maximum allowed character length for a member bio/description.</summary>
    public const int MaxBioDescriptionLength = 500;

    /// <summary>Maximum allowed character length for a member phone number.</summary>
    public const int MaxPhoneNumberLength = 32;

    /// <summary>Maximum allowed character length for a member password (bounds PBKDF2 input cost).</summary>
    public const int MaxPasswordLength = 256;

    /// <summary>Maximum stored character length for a device name.</summary>
    public const int MaxDeviceNameLength = 80;

    /// <summary>Maximum normalized character length of an email address (RFC 5321 path limit; default, the owner may change it).</summary>
    public const int MaxEmailLength = 254;

    /// <summary>Minimum allowed character length for a member password.</summary>
    public const int MinPasswordLength = 8;

    /// <summary>Normalizes a slug by trimming whitespace and lowercasing with invariant culture.</summary>
    public static string NormalizeSlug(string? raw)
        => string.IsNullOrWhiteSpace(raw) ? string.Empty : raw.Trim().ToLowerInvariant();

    /// <summary>Returns <see langword="true"/> if <paramref name="normalizedSlug"/> satisfies URL-safe slug rules.</summary>
    public static bool IsValidSlug(string? normalizedSlug)
    {
        if (string.IsNullOrEmpty(normalizedSlug)
            || normalizedSlug.Length < MinSlugLength
            || normalizedSlug.Length > MaxSlugLength)
        {
            return false;
        }

        if (normalizedSlug[0] == '-' || normalizedSlug[^1] == '-')
        {
            return false;
        }

        for (int i = 0; i < normalizedSlug.Length; i++)
        {
            char c = normalizedSlug[i];
            bool isAsciiLower = c is >= 'a' and <= 'z';
            bool isDigit = c is >= '0' and <= '9';
            if (!isAsciiLower && !isDigit && c != '-')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns <see langword="true"/> if <paramref name="password"/> meets minimum non-whitespace length requirements.</summary>
    public static bool IsValidPassword(string? password)
        => !string.IsNullOrWhiteSpace(password) && password.Length >= MinPasswordLength && password.Length <= MaxPasswordLength;

    /// <summary>Attempts to trim and validate a member display name.</summary>
    public static bool TryNormalizeDisplayName(string? raw, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            normalized = string.Empty;
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.Length > MaxDisplayNameLength)
        {
            normalized = string.Empty;
            return false;
        }

        normalized = trimmed;
        return true;
    }

    /// <summary>Validates optional birthday fields (<c>0/0/0</c> = unset, or a valid calendar date between 1900 and 2100).</summary>
    public static bool IsValidBirthday(byte day, byte month, short year)
    {
        if (day == 0 && month == 0 && year == 0)
        {
            return true;
        }

        if (year is < 1900 or > 2100 || month is < 1 or > 12 || day is < 1 or > 31)
        {
            return false;
        }

        return day <= DateTime.DaysInMonth(year, month);
    }

    /// <summary>Normalizes and validates optional profile bio description and phone number.</summary>
    public static bool TryNormalizeProfileDetails(
        string? rawBioDescription,
        string? rawPhoneNumber,
        out string normalizedBio,
        out string normalizedPhone)
    {
        normalizedBio = (rawBioDescription ?? string.Empty).Trim();
        normalizedPhone = (rawPhoneNumber ?? string.Empty).Trim();
        if (normalizedBio.Length > MaxBioDescriptionLength || normalizedPhone.Length > MaxPhoneNumberLength)
        {
            normalizedBio = string.Empty;
            normalizedPhone = string.Empty;
            return false;
        }

        return true;
    }
}
