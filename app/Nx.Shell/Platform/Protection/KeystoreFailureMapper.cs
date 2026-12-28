// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Security.Cryptography;
using Nx.Socket.Sessions.Protection;

namespace Nx.Shell.Platform.Protection;

/// <summary>How a hardware-keystore failure must be treated by callers.</summary>
internal enum KeystoreFailureKind
{
    /// <summary>The key or the data is unusable for good (invalidated or unrecoverable key, bad authentication tag).</summary>
    Permanent = 0,

    /// <summary>The keystore cannot be used right now (provider or keystore error, other key problem); retry later.</summary>
    Transient = 1,

    /// <summary>The key itself is gone for good (the platform says that it is invalidated).</summary>
    KeyLost = 2,

    /// <summary>The platform does not say whether it passes: transient a few times, then treated as a lost key whose entry stays.</summary>
    Unclear = 3,
}

/// <summary>
/// Maps a sorted keystore failure to the exception contract of <see cref="Nx.Socket.Sessions.Abstractions.ISecretProtector"/>.
/// The messages carry only the exception type name and the platform's error code, never secrets.
/// </summary>
internal static class KeystoreFailureMapper
{
    /// <summary>Maps a classified failure.</summary>
    /// <param name="kind">The classification.</param>
    /// <param name="failureTypeName">The platform exception type name (diagnostics only).</param>
    /// <param name="inner">The underlying exception.</param>
    /// <returns>A <see cref="SecretKeyLostException"/> for a lost key, a <see cref="CryptographicException"/> for other permanent failures, a <see cref="SecretStoreUnavailableException"/> for transient ones.</returns>
    public static Exception Map(KeystoreFailureKind kind, string failureTypeName, Exception? inner)
        => kind switch
        {
            KeystoreFailureKind.KeyLost => new SecretKeyLostException("The Keystore key is gone for good (" + failureTypeName + ").", inner),
            KeystoreFailureKind.Permanent => new CryptographicException("The Keystore key or the stored secret is unusable (" + failureTypeName + ").", inner),
            KeystoreFailureKind.Transient or KeystoreFailureKind.Unclear or _ => new SecretStoreUnavailableException("The Android Keystore could not be used (" + failureTypeName + ").", inner),
        };
}
