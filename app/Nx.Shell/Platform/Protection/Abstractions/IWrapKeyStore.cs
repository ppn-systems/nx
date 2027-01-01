// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Security.Cryptography;
using Nx.Socket.Sessions.Protection;

#pragma warning disable IDE0130 // Client interfaces must live in an *.Abstractions namespace (architecture rule); the file stays beside its implementations.
namespace Nx.Shell.Platform.Protection.Abstractions.Abstractions;
#pragma warning restore IDE0130

/// <summary>
/// Holds the single 32-byte AES wrap key of a platform (Keychain item, Secret Service item or owner-only file).
/// Sign-out, account removal and this abstraction never delete the key.
/// </summary>
internal interface IWrapKeyStore
{
    /// <summary>Reads the wrap key. The caller owns (and zeroes) the array.</summary>
    /// <param name="key">The key, or <see langword="null"/> when the store is reachable and holds none.</param>
    /// <returns><see langword="true"/> when a key exists.</returns>
    /// <exception cref="SecretStoreUnavailableException">The store cannot be reached right now; absence is never inferred from a failure.</exception>
    /// <exception cref="CryptographicException">A stored value exists but is malformed (permanent).</exception>
    bool TryGetKey(out byte[]? key);

    /// <summary>Creates the key only if none exists (under a lock) and returns it; an existing key is returned unchanged.</summary>
    /// <returns>The key; the caller owns (and zeroes) the array.</returns>
    byte[] CreateKey();
}
