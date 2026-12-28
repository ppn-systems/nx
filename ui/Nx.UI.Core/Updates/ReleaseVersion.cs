// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.UI.Core.Updates;

/// <summary>Comparable semantic version parsed from a release tag or build version.</summary>
public readonly record struct ReleaseVersion : IComparable<ReleaseVersion>
{
    /// <summary>Initializes a parsed semantic version.</summary>
    public ReleaseVersion(int major, int minor, int patch, string prerelease = "")
    {
        this.Major = major;
        this.Minor = minor;
        this.Patch = patch;
        this.Prerelease = prerelease ?? string.Empty;
    }

    /// <summary>Major version component.</summary>
    public int Major { get; }

    /// <summary>Minor version component.</summary>
    public int Minor { get; }

    /// <summary>Patch version component.</summary>
    public int Patch { get; }

    /// <summary>Optional prerelease suffix without leading hyphen.</summary>
    public string Prerelease { get; }

    /// <summary>Attempts to parse a version string such as <c>1.2.3</c> or <c>v1.2.3-beta.1+abc</c>.</summary>
    public static bool TryParse(string? text, out ReleaseVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmed = text.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        int plusIndex = trimmed.IndexOf('+', StringComparison.Ordinal);
        if (plusIndex >= 0)
        {
            trimmed = trimmed[..plusIndex];
        }

        string prerelease = string.Empty;
        int dashIndex = trimmed.IndexOf('-', StringComparison.Ordinal);
        if (dashIndex >= 0)
        {
            prerelease = trimmed[(dashIndex + 1)..];
            trimmed = trimmed[..dashIndex];
        }

        string[] parts = trimmed.Split('.');
        if (parts.Length < 2 || parts.Length > 4)
        {
            return false;
        }

        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor))
        {
            return false;
        }

        int patch = 0;
        if (parts.Length >= 3
            && !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out patch))
        {
            return false;
        }

        version = new ReleaseVersion(major, minor, patch, prerelease);
        return true;
    }

    /// <inheritdoc />
    public int CompareTo(ReleaseVersion other)
    {
        int cmp = this.Major.CompareTo(other.Major);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = this.Minor.CompareTo(other.Minor);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = this.Patch.CompareTo(other.Patch);
        if (cmp != 0)
        {
            return cmp;
        }

        bool leftStable = string.IsNullOrEmpty(this.Prerelease);
        bool rightStable = string.IsNullOrEmpty(other.Prerelease);
        if (leftStable && rightStable)
        {
            return 0;
        }

        if (leftStable)
        {
            return 1;
        }

        if (rightStable)
        {
            return -1;
        }

        return ComparePrerelease(this.Prerelease, other.Prerelease);
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return string.IsNullOrEmpty(this.Prerelease)
            ? string.Create(CultureInfo.InvariantCulture, $"{this.Major}.{this.Minor}.{this.Patch}")
            : string.Create(CultureInfo.InvariantCulture, $"{this.Major}.{this.Minor}.{this.Patch}-{this.Prerelease}");
    }

    /// <summary>Less-than operator.</summary>
    public static bool operator <(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) < 0;

    /// <summary>Greater-than operator.</summary>
    public static bool operator >(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) > 0;

    /// <summary>Less-than-or-equal operator.</summary>
    public static bool operator <=(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) <= 0;

    /// <summary>Greater-than-or-equal operator.</summary>
    public static bool operator >=(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) >= 0;

    private static int ComparePrerelease(string left, string right)
    {
        string[] leftIds = left.Split('.');
        string[] rightIds = right.Split('.');
        int count = Math.Min(leftIds.Length, rightIds.Length);
        for (int i = 0; i < count; i++)
        {
            bool leftNum = int.TryParse(leftIds[i], NumberStyles.None, CultureInfo.InvariantCulture, out int lVal);
            bool rightNum = int.TryParse(rightIds[i], NumberStyles.None, CultureInfo.InvariantCulture, out int rVal);
            if (leftNum && rightNum)
            {
                int numCmp = lVal.CompareTo(rVal);
                if (numCmp != 0)
                {
                    return numCmp;
                }
            }
            else if (leftNum != rightNum)
            {
                return leftNum ? -1 : 1;
            }
            else
            {
                int strCmp = string.CompareOrdinal(leftIds[i], rightIds[i]);
                if (strCmp != 0)
                {
                    return strCmp;
                }
            }
        }

        return leftIds.Length.CompareTo(rightIds.Length);
    }
}
