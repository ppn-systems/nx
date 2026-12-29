// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Install.Domain;

namespace Nx.Install.Application;

/// <summary>What a started installer process does.</summary>
public enum StartupKind
{
    /// <summary>Open the window.</summary>
    Window = 0,

    /// <summary>Do the work of another process's window.</summary>
    Worker = 1,

    /// <summary>Do the work without a window.</summary>
    Silent = 2,

    /// <summary>Refuse a silent run without administrator rights.</summary>
    RefuseSilent = 3,

    /// <summary>Copy the uninstaller to the temporary folder and continue there.</summary>
    Relocate = 4,
}

/// <summary>Decides what a started installer process does.</summary>
public static class StartupRoute
{
    /// <summary>The route of <paramref name="command"/> for a process started from <paramref name="selfPath"/>.</summary>
    public static StartupKind Decide(InstallCommand command, InstallLocations locations, string? selfPath, bool elevated)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(locations);

        if (command.Worker)
        {
            return StartupKind.Worker;
        }

        if (command.Silent)
        {
            return elevated ? StartupKind.Silent : StartupKind.RefuseSilent;
        }

        bool inside = InstallLocations.IsInside(selfPath, locations.InstallDirectory)
            || InstallLocations.IsInside(selfPath, locations.SetupDirectory);
        return command.Operation == InstallOperation.Uninstall && !command.FromTemp && inside
            ? StartupKind.Relocate
            : StartupKind.Window;
    }
}
