// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;

namespace Nx.UI.Core.Storage;

/// <summary>
/// Centralized client local application data directories and well-known file paths.
/// </summary>
public static class ClientStoragePaths
{
    /// <summary>Root per-user local application data directory (<c>%LocalAppData%/PPNSystems/Nx</c>).</summary>
    public static string AppDataRootDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PPNSystems",
        "Nx");

    /// <summary>Path to persisted user preferences JSON.</summary>
    public static string PreferencesFilePath => Path.Combine(AppDataRootDirectory, "preferences.json");

    /// <summary>Path to persisted TOFU pinned server keys JSON.</summary>
    public static string KnownHostsFilePath => Path.Combine(AppDataRootDirectory, "known_hosts.json");

    /// <summary>Directory storing captured screenshot previews.</summary>
    public static string CapturesDirectory => Path.Combine(AppDataRootDirectory, "captures");

    /// <summary>Directory storing downloaded media previews.</summary>
    public static string MediaDirectory => Path.Combine(AppDataRootDirectory, "media");

    /// <summary>Directory storing temporary clearable cache files.</summary>
    public static string CacheDirectory => Path.Combine(AppDataRootDirectory, "cache");
}
