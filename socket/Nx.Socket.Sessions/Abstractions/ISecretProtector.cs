// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Socket.Sessions.Protection;

namespace Nx.Socket.Sessions.Abstractions;

/// <summary>
/// Protects a small local secret (the session vault file or a database key) with the platform secure store.
/// Both operations are synchronous on purpose: they run inside the vault and key-store locked sections, off the UI thread.
/// Implementations never log, and never put key material, blobs or paths into exception messages.
/// </summary>
public interface ISecretProtector
{
    /// <summary>Gets the scheme this protector writes.</summary>
    SecretScheme Scheme { get; }

    /// <summary>Protects <paramref name="plain"/> and returns a full <see cref="SecretEnvelope"/>.</summary>
    /// <param name="plain">The secret bytes; the caller keeps ownership.</param>
    /// <param name="purpose">What the secret is; bound into the authenticated data so blobs cannot be swapped.</param>
    /// <returns>The envelope bytes to store.</returns>
    /// <exception cref="SecretStoreUnavailableException">The OS store cannot be reached right now (transient).</exception>
    /// <exception cref="System.Security.Cryptography.CryptographicException">The secret cannot be protected (permanent).</exception>
    byte[] Protect(byte[] plain, SecretPurpose purpose);

    /// <summary>Recovers the secret from <paramref name="stored"/>, accepting the legacy pre-envelope forms.</summary>
    /// <param name="stored">The stored bytes (an envelope or a legacy form).</param>
    /// <param name="purpose">The expected purpose.</param>
    /// <param name="needsUpgrade"><see langword="true"/> when the bytes are a legacy form or were written by a weaker scheme than <see cref="Scheme"/>.</param>
    /// <returns>The plaintext; the caller owns (and should zero) the array.</returns>
    /// <exception cref="SecretStoreUnavailableException">The OS store cannot be reached right now (transient).</exception>
    /// <exception cref="System.Security.Cryptography.CryptographicException">The bytes cannot be decoded (permanent).</exception>
    byte[] Unprotect(byte[] stored, SecretPurpose purpose, out bool needsUpgrade);
}
