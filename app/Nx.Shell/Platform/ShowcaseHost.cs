// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Abstractions;

namespace Nx.Shell.Platform;

/// <summary>Process-wide hook a desktop head sets before the shell starts to opt in to the offline demo workspace.</summary>
public static class ShowcaseHost
{
    /// <summary>Creates the demo session; <see langword="null"/> (the default) means the demo is not available.</summary>
    public static Func<IWorkspaceSession>? SessionFactory { get; set; }
}
