// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Registry;

/// <summary>
/// Registration status of an account in the tenant registry.
/// </summary>
public enum RegistryAccountStatus
{
    /// <summary>Account is registered and active.</summary>
    Registered = 1,

    /// <summary>Account is disabled in the tenant registry.</summary>
    Disabled = 2,

    /// <summary>Account is not registered in the tenant registry.</summary>
    NotRegistered = 3,
}
