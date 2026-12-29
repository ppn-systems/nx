// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Install.Abstractions;

/// <summary>The app's Start menu and desktop shortcuts, for all users or for the current one.</summary>
public interface IShortcutManager
{
    /// <summary>Creates the wanted shortcuts and removes the others of the same scope.</summary>
    void SetShortcuts(
        string displayName,
        string targetExePath,
        string installDir,
        string appUserModelId,
        bool startMenu,
        bool desktop);

    /// <summary>Removes both shortcuts.</summary>
    void RemoveShortcuts(string displayName, bool allUsers);
}
