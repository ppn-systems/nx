// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Eyc;

/// <summary>
/// Error codes defined by the abstract <see cref="IEycRegistry"/> contract.
/// </summary>
public enum EycErrorCode
{
    /// <summary>Organization or account is unknown to EYC.</summary>
    NotRegistered = 1,

    /// <summary>Organization, account, or server is suspended by EYC.</summary>
    Suspended = 2,

    /// <summary>License or server activation has expired.</summary>
    Expired = 3,

    /// <summary>Query payload was malformed.</summary>
    InvalidRequest = 4,

    /// <summary>Server activation credential was rejected by EYC.</summary>
    Unauthorized = 5,

    /// <summary>EYC rate-limited the request.</summary>
    RateLimited = 6,

    /// <summary>EYC registry is unreachable or timed out.</summary>
    Unavailable = 7,
}
