// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Retention;

/// <summary>Retry delay for a stored-object deletion that failed: 2^n minutes, n clamped to [1, 16], capped at six hours.</summary>
public static class ObjectDeletionBackoff
{
    /// <summary>Longest delay between two deletion attempts.</summary>
    public static readonly TimeSpan Cap = TimeSpan.FromHours(6);

    /// <summary>Delay after <paramref name="failedAttempts"/> failures.</summary>
    public static TimeSpan Delay(int failedAttempts)
    {
        int exponent = Math.Clamp(failedAttempts, 1, 16);
        TimeSpan delay = TimeSpan.FromMinutes(Math.Pow(2, exponent));
        return delay > Cap ? Cap : delay;
    }
}
