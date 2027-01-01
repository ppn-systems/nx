// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Shell.Platform.Protection;
using Nx.Socket.Sessions.Protection;
using Nx.UI.Storage;
using Nx.UI.Storage.LocalStore.ScopeKeys;

namespace Nx.Shell.Platform.Vault;

/// <summary>
/// Creates the desktop <see cref="Nx.UI.Core.Storage.Abstractions.IScopeKeyStore"/>. The per-scope database key stays in <c>db.key</c>, protected through
/// <see cref="SecretProtectorFactory"/> (DPAPI, Keychain, Secret Service or owner-only wrap-key file, or the head's Keystore protector).
/// A key stored by an earlier build (32 raw bytes or a raw DPAPI blob) is read as before and re-wrapped in place on its first use;
/// the key value never changes, so the existing database and media cache stay readable.
/// </summary>
public static class DesktopScopeKeyStoreFactory
{
    /// <summary>Creates the store for the current platform.</summary>
    /// <returns>The store.</returns>
    public static FileScopeKeyStore Create()
    {
        SecretProtectorSelection selection = SecretProtectorFactory.Create();
        FileScopeKeyStore store = new(
            protect: key => selection.Protector.Protect(key, SecretPurpose.DatabaseKey),
            unprotect: stored => UnprotectKey(selection, stored),
            isCurrentFormat: stored => selection.IsCurrent(stored, SecretPurpose.DatabaseKey));
        MediaDiskCache.UseKeyStore(store);
        return store;
    }

    private static byte[] UnprotectKey(SecretProtectorSelection selection, byte[] stored)
    {
        try
        {
            return selection.Protector.Unprotect(stored, SecretPurpose.DatabaseKey, out _);
        }
        catch (SecretEnvelopeVersionException ex)
        {
            // A newer app wrote this key: keep it untouched and report it as unusable instead of corrupt.
            throw new ScopeKeyUnavailableException("The database key was written by a newer app version; it was left untouched.", ex, isPermanent: true);
        }
    }
}
