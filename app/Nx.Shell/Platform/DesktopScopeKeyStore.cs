// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Security.Cryptography;
using Nx.UI.Storage;
using Nx.UI.Storage.LocalStore;

namespace Nx.Shell.Platform;

/// <summary>Creates the desktop <see cref="Nx.UI.Core.Abstractions.IScopeKeyStore"/>: DPAPI-protected on Windows, owner-only file elsewhere.</summary>
public static class DesktopScopeKeyStore
{
    private static readonly byte[] s_entropy = "Nx.workspace.db.v1"u8.ToArray();

    /// <summary>Creates the store for the current platform.</summary>
    public static FileScopeKeyStore Create()
    {
        FileScopeKeyStore store = OperatingSystem.IsWindows()
            ? new FileScopeKeyStore(
                protect: static key => OperatingSystem.IsWindows() ? ProtectWindows(key) : key,
                unprotect: static blob => OperatingSystem.IsWindows() ? UnprotectWindows(blob) : blob)
            : new FileScopeKeyStore();
        MediaDiskCache.UseKeyStore(store);
        return store;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static byte[] ProtectWindows(byte[] key)
        => ProtectedData.Protect(key, s_entropy, DataProtectionScope.CurrentUser);

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static byte[] UnprotectWindows(byte[] blob)
        => ProtectedData.Unprotect(blob, s_entropy, DataProtectionScope.CurrentUser);
}
