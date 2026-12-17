// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Platform;

/// <summary>
/// User-selected theme variant preference.
/// </summary>
public enum NxThemePreference
{
    /// <summary>Follow the operating system theme.</summary>
    System = 0,

    /// <summary>Force light theme.</summary>
    Light = 1,

    /// <summary>Force dark theme.</summary>
    Dark = 2,
}
