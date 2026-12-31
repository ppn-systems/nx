// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Abstractions.Persistence.Omnichannel.Routing;

/// <summary>
/// Persistence port for the transactional auto-assignment concern: first assignment under the account advisory lock.
/// Every method is scoped by <see cref="OrganizationId"/>.
/// </summary>
public interface IAutoAssignStore
{
    /// <summary>
    /// Assigns one unassigned open conversation under <c>pg_advisory_xact_lock</c> of the channel account: re-checks the
    /// conversation, applies the strategy, updates assignees, the cycle and <c>last_assigned_at</c>. Idempotent: an
    /// already assigned or non-open conversation yields no assignee.
    /// </summary>
    Task<AutoAssignResult> TryAutoAssignAsync(
        OrganizationId organizationId,
        Guid conversationId,
        AutoAssignRequest request,
        CancellationToken ct = default);
}
