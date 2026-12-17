// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Concurrent;

namespace Nx.Application.Identity;

/// <summary>
/// Tracks failed authentication attempts per connection key and signals disconnect past <see cref="MaxFailedAttemptsPerConnection"/>.
/// </summary>
public sealed class ConnectionAuthThrottle
{
    /// <summary>Maximum number of failed sign-in attempts before disconnecting.</summary>
    public const int MaxFailedAttemptsPerConnection = 5;

    private readonly ConcurrentDictionary<ulong, int> _failedAttempts = new();

    /// <summary>
    /// Increments the failed sign-in counter for <paramref name="connectionKey"/> and returns
    /// <see langword="true"/> once <see cref="MaxFailedAttemptsPerConnection"/> is reached.
    /// </summary>
    public bool RecordFailedAttempt(ulong connectionKey)
    {
        int next = _failedAttempts.AddOrUpdate(connectionKey, 1, static (_, count) => count + 1);
        return next >= MaxFailedAttemptsPerConnection;
    }

    /// <summary>Resets tracked failed sign-in attempts for <paramref name="connectionKey"/>.</summary>
    public void ResetAttempts(ulong connectionKey)
        => _ = _failedAttempts.TryRemove(connectionKey, out _);

    /// <summary>Clears any tracking state associated with a disconnected <paramref name="connectionKey"/>.</summary>
    public void ClearConnection(ulong connectionKey)
        => _ = _failedAttempts.TryRemove(connectionKey, out _);
}
