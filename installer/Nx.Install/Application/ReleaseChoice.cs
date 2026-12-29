// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Install.Domain;

namespace Nx.Install.Application;

/// <summary>Which release is meant.</summary>
public static class ReleaseChoice
{
    /// <summary>The release named <paramref name="version"/>, or without a name the newest stable one.</summary>
    public static ReleasePackage Select(IReadOnlyList<ReleasePackage> available, string? version)
    {
        ArgumentNullException.ThrowIfNull(available);
        if (available.Count == 0)
        {
            throw new InstallFailedException(InstallFailure.NoPackage);
        }

        if (string.IsNullOrWhiteSpace(version))
        {
            return available[IndexOfNewestStable(available)];
        }

        int index = IndexOf(available, version);
        return index >= 0 ? available[index] : throw new InstallFailedException(InstallFailure.VersionNotOffered, version.Trim());
    }

    /// <summary>The first release that is not a prerelease, else the first one.</summary>
    public static int IndexOfNewestStable(IReadOnlyList<ReleasePackage> available)
    {
        ArgumentNullException.ThrowIfNull(available);
        for (int i = 0; i < available.Count; i++)
        {
            if (!available[i].IsPrerelease)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>Where <paramref name="version"/> is, with or without its <c>v</c>; -1 when it is not there.</summary>
    public static int IndexOf(IReadOnlyList<ReleasePackage> available, string? version)
    {
        ArgumentNullException.ThrowIfNull(available);
        string? wanted = version?.Trim().TrimStart('v', 'V');
        for (int i = 0; i < available.Count; i++)
        {
            if (string.Equals(available[i].Version.TrimStart('v', 'V'), wanted, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }
}
