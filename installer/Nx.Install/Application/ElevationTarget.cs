// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Install.Domain;

namespace Nx.Install.Application;

/// <summary>Which installer the window starts with administrator rights.</summary>
public static class ElevationTarget
{
    /// <summary>
    /// The file to elevate, or <see langword="null"/> when a 32-bit installer has none it may elevate.
    /// <para>
    /// The 64-bit installer elevates itself; its copy in the temporary folder, where anyone can write, elevates an
    /// installed one. The 32-bit installer loads a kernel32.dll lying beside it, so it is only ever elevated from where
    /// administrators alone write: the install folder or the folder of the MSI.
    /// </para>
    /// <para>
    /// After a success the window's own file may be gone, with the setup folder or into the temporary folder of Windows,
    /// so it elevates the installer beside the app.
    /// </para>
    /// </summary>
    public static string? Choose(
        bool is32BitProcess, bool fromTemp, string selfPath, InstallLocations locations, Func<string, bool> exists,
        bool afterSuccess = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(selfPath);
        ArgumentNullException.ThrowIfNull(locations);
        ArgumentNullException.ThrowIfNull(exists);

        if (afterSuccess && exists(locations.InstallerPath))
        {
            return locations.InstallerPath;
        }

        if (!is32BitProcess)
        {
            return !fromTemp ? selfPath
                : exists(locations.InstallerPath) ? locations.InstallerPath
                : locations.OtherSetupInstallerPath is { } other && exists(other) ? other
                : locations.SetupInstallerPath;
        }

        // A 32-bit installer has no other setup folder, so nothing outside its own two counts.
        return !fromTemp && locations.Holds(selfPath) ? selfPath
            : exists(locations.InstallerPath) ? locations.InstallerPath
            : exists(locations.SetupInstallerPath) ? locations.SetupInstallerPath
            : null;
    }
}
