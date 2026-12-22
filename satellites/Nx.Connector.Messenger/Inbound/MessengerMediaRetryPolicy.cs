// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Connector.Messenger.Inbound;

/// <summary>
/// Retry schedule of one attachment download: 15 s doubling per attempt (15, 30, 60, 120 s), at most five attempts, so the waits
/// (225 s in total) stay inside the Host's ten-minute media hold.
/// </summary>
internal sealed class MessengerMediaRetryPolicy
{
    /// <summary>Gets the default policy.</summary>
    public static readonly MessengerMediaRetryPolicy Default = new();

    /// <summary>Attempts after which a transient failure gives up (the claim counts attempts).</summary>
    public int MaxAttempts => 5;

    /// <summary>Wait before the next claim after <paramref name="attempt"/> (1-based) failed.</summary>
    public TimeSpan DelayAfterAttempt(int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);
        return TimeSpan.FromSeconds(15d * Math.Pow(2, Math.Min(attempt, this.MaxAttempts) - 1));
    }

    /// <summary>Returns whether a transient failure at <paramref name="attempt"/> must be given up instead of released.</summary>
    public bool IsExhausted(int attempt) => attempt >= this.MaxAttempts;
}
