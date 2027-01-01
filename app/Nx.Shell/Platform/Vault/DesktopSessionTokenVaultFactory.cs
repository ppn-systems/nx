// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Shell.Platform.Protection;
using Nx.Socket.Sessions.Protection;

namespace Nx.Shell.Platform.Vault;

/// <summary>
/// Creates the desktop session token vault. The vault file stays the container (atomic write, backup, quarantine); the OS secure store
/// protects it through <see cref="SecretProtectorFactory"/>: Windows DPAPI, macOS/iOS Keychain, Linux Secret Service (an owner-only
/// wrap-key file when none is reachable), or the protector a platform head supplies (Android Keystore). Files written by earlier
/// builds (plaintext or raw DPAPI) are read as before and upgraded in place, so nobody is signed out.
/// </summary>
public static class DesktopSessionTokenVaultFactory
{
    /// <summary>Creates the vault for the current platform.</summary>
    /// <returns>The vault.</returns>
    public static FileSessionTokenVault Create()
    {
        SecretProtectorSelection selection = SecretProtectorFactory.Create();
        return new FileSessionTokenVault(
            protect: plain => selection.Protector.Protect(plain, SecretPurpose.SessionVault),
            unprotect: stored => selection.Protector.Unprotect(stored, SecretPurpose.SessionVault, out _),
            isCurrentFormat: stored => selection.IsCurrent(stored, SecretPurpose.SessionVault));
    }
}
