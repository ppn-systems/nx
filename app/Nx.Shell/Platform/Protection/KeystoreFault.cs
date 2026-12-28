// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Shell.Platform.Protection;

/// <summary>What the Android Keystore threw, by the role it has in the sorting.</summary>
public enum KeystoreError
{
    /// <summary>A provider, keystore or key problem that is none of the others.</summary>
    Other = 0,

    /// <summary>The platform says that the key is invalidated for good.</summary>
    Invalidated = 1,

    /// <summary>The entry is there or may be there, and the key was not given out.</summary>
    UnrecoverableKey = 2,

    /// <summary>The stored bytes do not match their authentication tag.</summary>
    BadTag = 3,

    /// <summary>Encrypting or decrypting failed. The platform wraps every Keystore failure in this, a passing one too.</summary>
    FailedOperation = 4,
}

/// <summary>A Keystore failure as plain values.</summary>
/// <param name="Error">What was thrown.</param>
/// <param name="HasCause">Whether it carries a cause.</param>
/// <param name="Code">The public error code of the platform's own cause (API 33 and later), or <see langword="null"/>.</param>
/// <param name="IsTransient">Whether that cause says that the failure can pass (API 33 and later).</param>
public readonly record struct KeystoreFault(KeystoreError Error, bool HasCause = false, int? Code = null, bool IsTransient = false);
