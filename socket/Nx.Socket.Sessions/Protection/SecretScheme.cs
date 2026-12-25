// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Security.Cryptography;

namespace Nx.Socket.Sessions.Protection;

/// <summary>How a stored secret is wrapped. The numeric values are part of the on-disk format.</summary>
public enum SecretScheme : byte
{
    /// <summary>Owner-only file with no wrapping.</summary>
    None = 0,

    /// <summary>Windows DPAPI (current user).</summary>
    WindowsDpapi = 1,

    /// <summary>AES-256-GCM under a wrap key held by the OS store (Keychain, Secret Service) or an owner-only file.</summary>
    AesGcmWrapKey = 2,

    /// <summary>AES-256-GCM under a non-exportable Android Keystore key.</summary>
    AndroidKeystore = 3,
}

/// <summary>What a protected secret is. Bound into the authenticated data, so a blob of one purpose never decodes as another.</summary>
public enum SecretPurpose : byte
{
    /// <summary>The device-session token vault file.</summary>
    SessionVault = 1,

    /// <summary>A per-scope 32-byte database key.</summary>
    DatabaseKey = 2,
}

/// <summary>
/// The OS secure store cannot be reached right now (locked keyring, no session bus, Keychain interaction not allowed).
/// Always transient: callers retry later and never treat it as "signed out". The message never contains secrets.
/// </summary>
public sealed class SecretStoreUnavailableException : IOException
{
    /// <summary>Initializes a new <see cref="SecretStoreUnavailableException"/>.</summary>
    /// <param name="message">Description with at most an API name and a status code.</param>
    /// <param name="inner">Underlying failure, if any.</param>
    public SecretStoreUnavailableException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>
/// The key that protected a secret is gone for good: the store answers that it holds none, or the platform says that the key
/// is invalidated. Never thrown for a store that is locked or unreachable. The message never contains secrets.
/// </summary>
public sealed class SecretKeyLostException : CryptographicException
{
    /// <summary>Initializes a new <see cref="SecretKeyLostException"/>.</summary>
    /// <param name="message">Description with at most an exception type name.</param>
    /// <param name="inner">Underlying failure, if any.</param>
    public SecretKeyLostException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>
/// The stored secret was written by a newer app version (unknown envelope version). It is intact, not corrupt: callers must leave it untouched
/// (never quarantine, rewrite or delete it) and ask the user to sign in again or update the app. The message never contains secrets.
/// </summary>
public sealed class SecretEnvelopeVersionException : Exception
{
    /// <summary>Initializes a new <see cref="SecretEnvelopeVersionException"/>.</summary>
    public SecretEnvelopeVersionException()
        : base("The stored secret was written by a newer app version; it was left untouched.")
    {
    }
}
