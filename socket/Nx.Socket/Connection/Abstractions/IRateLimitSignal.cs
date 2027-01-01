// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Connection.Abstractions;

/// <summary>
/// Raised when a call ends in a rate-limit rejection (<c>RATE_LIMITED</c>) after the SDK's own retries, if any.
/// </summary>
public interface IRateLimitSignal
{
    /// <summary>Raised when a request was finally rejected as rate limited.</summary>
    event Action? RateLimitRejected;
}
