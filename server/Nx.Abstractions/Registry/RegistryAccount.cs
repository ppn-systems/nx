// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Abstractions.Registry;

/// <summary>
/// Account registration record returned by the tenant registry.
/// </summary>
public sealed record RegistryAccount
{
    /// <summary>External tenant registry account identifier.</summary>
    public required string RegistryAccountId { get; init; }

    /// <summary>Account registration status.</summary>
    public required RegistryAccountStatus Status { get; init; }

    /// <summary>Timestamp when the tenant registry issued this assertion (UTC).</summary>
    public DateTimeOffset IssuedAt { get; init; }
}
