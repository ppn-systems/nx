// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Registry;

/// <summary>
/// Activation status of an Nx server instance in the tenant registry.
/// </summary>
public enum RegistryServerStatusKind
{
    /// <summary>Server activation is active and trusted.</summary>
    Active = 1,

    /// <summary>Server activation is suspended.</summary>
    Suspended = 2,

    /// <summary>Server activation has been permanently revoked.</summary>
    Revoked = 3,

    /// <summary>Server activation has expired.</summary>
    Expired = 4,
}
