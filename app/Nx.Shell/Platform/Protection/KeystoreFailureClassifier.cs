// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Shell.Platform.Protection;

/// <summary>
/// Decides how a Keystore failure is treated. From Android 12 (API 31) <c>getKey</c> takes the cause off a key that is
/// invalidated for good, so there a failure without a cause is a lost key. Whatever the platform does not say stays unclear.
/// </summary>
internal static class KeystoreFailureClassifier
{
    /// <summary>The first API level on which a missing key is told apart from a Keystore that does not answer.</summary>
    internal const int FirstApiThatSaysNotFound = 31;

    // android.security.KeyStoreException.ERROR_KEY_DOES_NOT_EXIST (also "permanently invalidated") and ERROR_KEY_CORRUPTED.
    private const int KeyDoesNotExist = 6;
    private const int KeyCorrupted = 7;

    /// <summary>Classifies one failure.</summary>
    /// <param name="fault">What was thrown.</param>
    /// <param name="apiLevel">The API level of the device.</param>
    /// <returns>How it is treated.</returns>
    internal static KeystoreFailureKind Classify(KeystoreFault fault, int apiLevel)
        => fault switch
        {
            { Error: KeystoreError.Invalidated } => KeystoreFailureKind.KeyLost,
            { Error: KeystoreError.BadTag } => KeystoreFailureKind.Permanent,
            { Error: KeystoreError.Other } => KeystoreFailureKind.Transient,
            { IsTransient: true } => KeystoreFailureKind.Transient,
            { Code: KeyDoesNotExist or KeyCorrupted } => KeystoreFailureKind.KeyLost,
            { Error: KeystoreError.UnrecoverableKey, HasCause: false } when apiLevel >= FirstApiThatSaysNotFound => KeystoreFailureKind.KeyLost,
            _ => KeystoreFailureKind.Unclear,
        };
}
