// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Handlers.Throttling;

/// <summary>Tunables for <see cref="ScopedRateLimiter"/>; the per-address tier is the per-connection limit multiplied by <see cref="AddressFactor"/>.</summary>
internal sealed record RateLimitSettings
{
    private readonly int _addressFactor = 50;

    /// <summary>Multiple of each connection limit that bounds the whole client address (1..1000).</summary>
    public int AddressFactor
    {
        get => this._addressFactor;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 1000);
            this._addressFactor = value;
        }
    }

    public int FrameworkRequestsPerSecond { get; init; } = 32;

    public int FrameworkBurst { get; init; } = 64;

    public int MaxSoftViolations { get; init; } = 5;

    public TimeSpan ViolationWindow { get; init; } = TimeSpan.FromSeconds(8);

    public TimeSpan ConnectionLockout { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan IdleEviction { get; init; } = TimeSpan.FromMinutes(3);

    public int SweepEveryEvaluations { get; init; } = 4096;

    public static RateLimitSettings Default { get; } = new();
}
