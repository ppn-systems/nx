// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Concurrent;
using Nx.Abstractions.Identity;

namespace Nx.Application.Identity;

/// <summary>
/// Tracks failed authentication attempts per connection key and signals disconnect past <see cref="MaxFailedAttemptsPerConnection"/>.
/// </summary>
public sealed class ConnectionAuthThrottle : IConnectionAuthThrottle
{
    /// <summary>Maximum number of failed sign-in attempts before disconnecting.</summary>
    public const int MaxFailedAttemptsPerConnection = 5;

    private readonly ConcurrentDictionary<ulong, int> _failedAttempts = new();

    /// <inheritdoc />
    public bool RecordFailedAttempt(ulong connectionKey)
    {
        int next = _failedAttempts.AddOrUpdate(connectionKey, 1, static (_, count) => count + 1);
        return next >= MaxFailedAttemptsPerConnection;
    }

    /// <inheritdoc />
    public void ResetAttempts(ulong connectionKey)
        => _ = _failedAttempts.TryRemove(connectionKey, out _);

    /// <inheritdoc />
    public void ClearConnection(ulong connectionKey)
        => _ = _failedAttempts.TryRemove(connectionKey, out _);
}
