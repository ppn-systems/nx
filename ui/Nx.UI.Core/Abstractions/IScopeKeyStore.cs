// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Holds the random 256-bit database key of each account scope. The key survives sign-out.
/// </summary>
public interface IScopeKeyStore
{
    /// <summary>Returns the 32-byte key of <paramref name="scopeKey"/>, creating it only when no key exists. The caller owns (and should zero) the array.</summary>
    /// <exception cref="System.IO.IOException">An existing key cannot be read or is unusable (an implementation throws a specific subtype); no new key is created and the stored one is left untouched.</exception>
    Task<byte[]> GetOrCreateDatabaseKeyAsync(string scopeKey, CancellationToken ct = default);

    /// <summary>Deletes the key of <paramref name="scopeKey"/> if present.</summary>
    Task DeleteDatabaseKeyAsync(string scopeKey, CancellationToken ct = default);
}
