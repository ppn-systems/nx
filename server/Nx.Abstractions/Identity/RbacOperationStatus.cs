// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Identity;

/// <summary>
/// Outcome status for provisioning and RBAC management operations.
/// </summary>
public enum RbacOperationStatus
{
    /// <summary>Operation succeeded.</summary>
    Ok = 0,

    /// <summary>Request parameters failed validation.</summary>
    Invalid = 1,

    /// <summary>Target entity was not found in the organization.</summary>
    NotFound = 2,

    /// <summary>A conflicting entity (e.g. duplicate email) already exists.</summary>
    Conflict = 3,

    /// <summary>Caller lacks the required permission or role priority.</summary>
    Forbidden = 4,
}
