// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Client.Sessions.Protection;
using Nx.Shell.Platform.Protection;
using Nx.UI.Storage;
using Nx.UI.Storage.LocalStore;

namespace Nx.Shell.Platform;

/// <summary>
/// Creates the desktop <see cref="Nx.UI.Core.Abstractions.IScopeKeyStore"/>. The per-scope database key stays in <c>db.key</c>, protected through
/// <see cref="SecretProtectorFactory"/> (DPAPI, Keychain, Secret Service or owner-only wrap-key file, or the head's Keystore protector).
/// A key stored by an earlier build (32 raw bytes or a raw DPAPI blob) is read as before and re-wrapped in place on its first use;
/// the key value never changes, so the existing database and media cache stay readable.
/// </summary>
public static class DesktopScopeKeyStore
{
    /// <summary>Creates the store for the current platform.</summary>
    /// <returns>The store.</returns>
    public static FileScopeKeyStore Create()
    {
        SecretProtectorSelection selection = SecretProtectorFactory.Create();
        FileScopeKeyStore store = new(
            protect: key => selection.Protector.Protect(key, SecretPurpose.DatabaseKey),
            unprotect: stored => selection.Protector.Unprotect(stored, SecretPurpose.DatabaseKey, out _),
            isCurrentFormat: stored => selection.IsCurrent(stored, SecretPurpose.DatabaseKey));
        MediaDiskCache.UseKeyStore(store);
        return store;
    }
}
