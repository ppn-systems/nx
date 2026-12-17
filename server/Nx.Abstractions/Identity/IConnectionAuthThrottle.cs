// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Identity;

/// <summary>
/// Tracks failed authentication attempts per live connection key and signals when to disconnect.
/// </summary>
public interface IConnectionAuthThrottle
{
    /// <summary>
    /// Increments failed authentication count for <paramref name="connectionKey"/> and returns
    /// <see langword="true"/> when the caller must be disconnected.
    /// </summary>
    bool RecordFailedAttempt(ulong connectionKey);

    /// <summary>Resets failed attempt counters after a successful sign-in on <paramref name="connectionKey"/>.</summary>
    void ResetAttempts(ulong connectionKey);

    /// <summary>Removes all state associated with a disconnected <paramref name="connectionKey"/>.</summary>
    void ClearConnection(ulong connectionKey);
}
