// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>
/// Segregated persistence port for refreshing members' RBAC summaries (role edit / delete fan-out and expiry).
/// </summary>
public interface IMemberRoleBatchStore
{
    /// <summary>
    /// Recomputes the stored summary of every member in <paramref name="memberIds"/> and bumps each <c>permission_epoch</c>.
    /// Reading the assignments and role catalog and writing the result are one step: no other change of roles or
    /// assignments in the organization commits in between. That holds for every writer of either (role upsert, delete and
    /// assignment, system-role sync, member provisioning, erasure), so a new writer has to serialize with this too.
    /// </summary>
    /// <param name="organizationId">The organization.</param>
    /// <param name="memberIds">The members; one that does not exist is absent from the result. Empty input touches nothing.</param>
    /// <param name="keepSummaryWithoutAssignments">
    /// Whether a member without any assignment keeps the stored summary; otherwise the summary of
    /// <see cref="EffectivePermissionSet.Empty"/> is written.
    /// </param>
    /// <param name="nowUtc">The instant expiring assignments are judged at.</param>
    /// <param name="ct">Cancels the refresh.</param>
    Task<IReadOnlyList<MemberPermissionRefresh>> RefreshMemberRoleSummariesAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberId> memberIds,
        bool keepSummaryWithoutAssignments,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
