// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Install.Abstractions;

/// <summary>Manages Start Menu and Desktop shortcuts for an installed brand.</summary>
public interface IShortcutManager
{
    /// <summary>Creates requested shortcuts for the installed executable.</summary>
    void CreateShortcuts(
        string displayName,
        string targetExePath,
        string installDir,
        string? appUserModelId,
        bool createStartMenu,
        bool createDesktop,
        bool allUsers);

    /// <summary>Removes Start Menu and Desktop shortcuts across accessible scopes.</summary>
    void RemoveShortcuts(string displayName);
}
