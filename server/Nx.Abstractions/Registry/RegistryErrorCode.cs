// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Registry;

/// <summary>
/// Error codes defined by the abstract <see cref="ITenantRegistry"/> contract.
/// </summary>
public enum RegistryErrorCode
{
    /// <summary>Organization or account is unknown to the tenant registry.</summary>
    NotRegistered = 1,

    /// <summary>Organization, account, or server is suspended by the tenant registry.</summary>
    Suspended = 2,

    /// <summary>License or server activation has expired.</summary>
    Expired = 3,

    /// <summary>Query payload was malformed.</summary>
    InvalidRequest = 4,

    /// <summary>Server activation credential was rejected by the tenant registry.</summary>
    Unauthorized = 5,

    /// <summary>Tenant registry rate-limited the request.</summary>
    RateLimited = 6,

    /// <summary>Tenant registry is unreachable or timed out.</summary>
    Unavailable = 7,
}
