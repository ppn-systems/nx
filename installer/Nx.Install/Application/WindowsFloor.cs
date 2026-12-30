// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Install.Domain;

namespace Nx.Install.Application;

/// <summary>The oldest Windows the app is installed on.</summary>
public static class WindowsFloor
{
    /// <summary>
    /// Windows 10 version 1607. <c>installer/msi/Package.wxs</c> refuses below the same build, and a test compares
    /// the two. Another floor is the owner's decision.
    /// </summary>
    public const int MinimumBuild = 14393;

    /// <summary>Whether <paramref name="operation"/> is refused on <paramref name="windows"/>. Removing never is.</summary>
    public static bool Refuses(InstallOperation operation, Version windows)
    {
        ArgumentNullException.ThrowIfNull(windows);
        return operation != InstallOperation.Uninstall && windows.Build < MinimumBuild;
    }
}
