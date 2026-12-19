// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Handlers.Throttling;

/// <summary>Which limiter tier refused a packet.</summary>
internal enum RateLimitScope : byte
{
    None = 0,
    Connection = 1,
    Address = 2,
}

/// <summary>Result of one limiter evaluation.</summary>
internal readonly record struct RateLimitVerdict(bool Allowed, RateLimitScope DeniedBy, int RetryAfterMs)
{
    public static RateLimitVerdict Allow { get; } = new(true, RateLimitScope.None, 0);
}
