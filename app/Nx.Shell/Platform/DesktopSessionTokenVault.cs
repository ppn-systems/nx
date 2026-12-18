// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Security.Cryptography;

namespace Nx.Shell.Platform;

/// <summary>
/// Creates the desktop session token vault. Windows: DPAPI (current user). macOS, Linux, Android and iOS: an owner-only file
/// under the per-user application data directory, weaker than an OS keychain and with the same protection as the database key
/// (<c>db.key</c>).
/// </summary>
public static class DesktopSessionTokenVault
{
    private static readonly byte[] s_entropy = "Nx.session.vault.v1"u8.ToArray();

    /// <summary>Creates the vault for the current platform.</summary>
    public static FileSessionTokenVault Create()
    {
        if (OperatingSystem.IsWindows())
        {
            return new FileSessionTokenVault(
                protect: static plain => OperatingSystem.IsWindows() ? ProtectWindows(plain) : plain,
                unprotect: static blob => OperatingSystem.IsWindows() ? UnprotectWindows(blob) : blob);
        }

        return new FileSessionTokenVault();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static byte[] ProtectWindows(byte[] plain)
        => ProtectedData.Protect(plain, s_entropy, DataProtectionScope.CurrentUser);

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static byte[] UnprotectWindows(byte[] blob)
        => ProtectedData.Unprotect(blob, s_entropy, DataProtectionScope.CurrentUser);
}
