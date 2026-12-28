// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Install.Abstractions;

/// <summary>Manages Windows Add/Remove Programs uninstall registration.</summary>
public interface IUninstallRegistry
{
    /// <summary>Returns <see langword="true"/> when a machine-wide HKLM uninstall entry exists.</summary>
    bool HasMachineEntry(string brandSlug);

    /// <summary>Returns <see langword="true"/> when any HKCU or HKLM custom uninstall entry exists.</summary>
    bool HasAnyEntry(string brandSlug);

    /// <summary>Registers or updates the uninstall entry in HKCU or HKLM.</summary>
    void Register(
        string brandSlug,
        string displayName,
        string storageCompany,
        string version,
        string installDir,
        string exePath,
        string installerExePath,
        string? defaultServerHost,
        bool machineScope);

    /// <summary>Removes uninstall entries from accessible registry hives.</summary>
    void Remove(string brandSlug);
}
