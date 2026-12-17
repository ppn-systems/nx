// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace Nx.Abstractions.Identity;

/// <summary>
/// Manages short-lived, single-use OIDC nonces and failed-attempt throttling bound to each connection key.
/// </summary>
public interface IConnectionNonceStore
{
    /// <summary>
    /// Attempts to mint and bind a new single-use nonce to <paramref name="connectionKey"/>.
    /// Returns <see langword="false"/> if the connection already holds the maximum active nonces.
    /// </summary>
    bool TryIssueNonce(ulong connectionKey, out string nonce, out DateTimeOffset expiresAtUtc);

    /// <summary>
    /// Returns a snapshot of non-expired nonces currently bound to <paramref name="connectionKey"/>.
    /// </summary>
    IReadOnlyList<string> GetActiveNonces(ulong connectionKey);

    /// <summary>
    /// Atomically consumes <paramref name="nonce"/> if it is active and bound to <paramref name="connectionKey"/>.
    /// </summary>
    bool TryConsumeNonce(ulong connectionKey, string? nonce);

    /// <summary>
    /// Increments failed completion count for <paramref name="connectionKey"/> and returns
    /// <see langword="true"/> when the caller must be disconnected.
    /// </summary>
    bool RecordFailedAttempt(ulong connectionKey);

    /// <summary>Removes all state associated with a disconnected <paramref name="connectionKey"/>.</summary>
    void ClearConnection(ulong connectionKey);
}
