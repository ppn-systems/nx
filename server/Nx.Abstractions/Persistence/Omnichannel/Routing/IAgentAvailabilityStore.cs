// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Abstractions.Persistence.Omnichannel.Routing;

/// <summary>
/// Persistence port for the agent availability concern: per-member receive status and the unreplied-conversation load counts.
/// Every method is scoped by <see cref="OrganizationId"/>.
/// </summary>
public interface IAgentAvailabilityStore
{
    /// <summary>Gets the receive status of one member; members without a row are <see cref="AgentAvailability.Available"/>.</summary>
    Task<AgentAvailability> GetAvailabilityAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>
    /// Sets the receive status of one member. <paramref name="audit"/> is written in the same transaction only when the
    /// status differs from the current one (no row means available).
    /// </summary>
    Task SetAvailabilityAsync(
        OrganizationId organizationId,
        MemberId memberId,
        AgentAvailability availability,
        MemberId updatedBy,
        AuditLogEntry? audit = null,
        CancellationToken ct = default);

    /// <summary>Lists the explicit receive statuses of the organization (members without a row are available).</summary>
    Task<IReadOnlyList<AgentStatus>> ListAvailabilityAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>Counts assigned and unreplied conversations for the given members.</summary>
    Task<IReadOnlyList<AgentLoad>> GetLoadsAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> memberIds,
        CancellationToken ct = default);
}
