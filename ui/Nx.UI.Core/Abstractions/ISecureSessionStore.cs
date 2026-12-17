// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Platform-backed secret store for per-scope <c>nxs_</c> session tokens.
/// </summary>
public interface ISecureSessionStore
{
    /// <summary>Reads the session token stored for <paramref name="scopeKey"/>, or <see langword="null"/>.</summary>
    Task<string?> ReadTokenAsync(string scopeKey, CancellationToken ct = default);

    /// <summary>Writes or rotates the session token stored for <paramref name="scopeKey"/>.</summary>
    Task WriteTokenAsync(string scopeKey, string token, CancellationToken ct = default);

    /// <summary>Deletes the session token for <paramref name="scopeKey"/> on sign-out or remote wipe.</summary>
    Task DeleteTokenAsync(string scopeKey, CancellationToken ct = default);
}
