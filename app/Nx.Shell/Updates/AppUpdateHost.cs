// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Updates.Abstractions;

namespace Nx.Shell.Updates;

/// <summary>Platform registration slot for the active <see cref="IAppUpdateService"/>.</summary>
public static class AppUpdateHost
{
    /// <summary>Gets or sets the platform update service installed before <see cref="ShellApplication"/> initializes.</summary>
    public static IAppUpdateService? Service { get; set; }
}
