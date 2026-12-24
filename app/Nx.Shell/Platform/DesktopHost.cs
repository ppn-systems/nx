// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Abstractions;

namespace Nx.Shell.Platform;

/// <summary>What the desktop head fills before the shell starts.</summary>
public static class DesktopHost
{
    /// <summary>The lock of this run and its signal; <see langword="null"/> where only one start is not enforced.</summary>
    public static SingleInstance? Instance { get; set; }

    /// <summary>The platform's notifications; <see langword="null"/> (the default) where there are none.</summary>
    public static IDesktopNotifier? Notifier { get; set; }
}
