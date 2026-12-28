// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Install.Abstractions;

/// <summary>Manages Windows Startup registration for an installed brand.</summary>
public interface IStartupRegistrar
{
    /// <summary>Creates or updates the Windows Startup entry.</summary>
    void SetEntry(string startupWindowsFile, string targetExePath);

    /// <summary>Updates an existing Windows Startup entry without creating a new one.</summary>
    void SyncEntryIfPresent(string startupWindowsFile, string targetExePath);

    /// <summary>Removes the Windows Startup entry if present.</summary>
    void RemoveEntry(string startupWindowsFile);
}
