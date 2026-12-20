// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Domain.Identity;

/// <summary>
/// Result of resolving requested roles against caller authority: the decision status, the validated assignments and
/// the effective permission set compiled from the same catalog pass.
/// </summary>
public sealed record AssignableRolesResolution(
    OpStatus Status,
    IReadOnlyList<MemberRoleAssignment> Assignments,
    IReadOnlyList<MemberAssignedRole> AssignedRoles,
    EffectivePermissionSet Effective)
{
    /// <summary>Creates a rejected resolution carrying <paramref name="status"/> and empty results.</summary>
    public static AssignableRolesResolution Rejected(OpStatus status)
        => new(status, [], [], EffectivePermissionSet.Empty);
}
