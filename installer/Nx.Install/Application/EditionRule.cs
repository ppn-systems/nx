// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Install.Domain;

namespace Nx.Install.Application;

/// <summary>A computer has one edition of a brand, 32-bit or 64-bit: both write the same entry of Installed apps.</summary>
public static class EditionRule
{
    /// <summary>
    /// Whether this installer refuses because the other edition is installed: its entry is in the other registry view
    /// and not in this program's own. A 32-bit Windows has a single view, where an entry found "in the other" is this
    /// edition's own, so nothing is refused there. Removing is never refused.
    /// </summary>
    public static bool Refuses(InstallOperation operation, bool is64BitOperatingSystem, bool ownViewHasEntry, bool otherViewHasEntry) =>
        operation != InstallOperation.Uninstall && is64BitOperatingSystem && otherViewHasEntry && !ownViewHasEntry;
}
