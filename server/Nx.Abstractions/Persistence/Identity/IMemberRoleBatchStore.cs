// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>
/// Segregated persistence port for refreshing many members' RBAC summaries at once (role edit / delete fan-out).
/// </summary>
public interface IMemberRoleBatchStore
{
    /// <summary>
    /// Lists all RBAC role assignments for every member in <paramref name="memberIds"/> inside <paramref name="organizationId"/> in one read.
    /// Empty input returns an empty list without touching the store.
    /// </summary>
    Task<IReadOnlyList<(MemberId MemberId, MemberAssignedRole Assignment)>> ListMemberRoleAssignmentsForMembersAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default);

    /// <summary>
    /// Updates the summary role/capabilities of every member in <paramref name="updates"/> and bumps each <c>permission_epoch</c> in one write.
    /// Returns one entry per updated row; a member id that matches no row is absent. Empty input returns an empty list without touching the store.
    /// </summary>
    Task<IReadOnlyList<(MemberId MemberId, int PermissionEpoch)>> UpdateMemberRoleSummariesAndBumpEpochAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberRoleSummaryUpdate> updates,
        CancellationToken ct = default);
}
