// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Abstractions.Omnichannel;

/// <summary>
/// Omnichannel auto-distribution: routing settings, agent availability, self-claim, automatic assignment,
/// queue draining and escalation. Request operations re-check permissions server-side.
/// </summary>
public interface IOmniRoutingService
{
    /// <summary>Gets the routing settings and pool of a channel account.</summary>
    Task<OmniRoutingSettingsResult> GetSettingsAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Replaces the routing settings and pool.</summary>
    Task<OpStatus> SetSettingsAsync(RequestContext context, SetOmniRoutingSettingsCommand command, CancellationToken ct = default);

    /// <summary>Restarts the weighted cycle with the current weights.</summary>
    Task<OpStatus> ResetCycleAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Lists agent availability, presence and workload.</summary>
    Task<OmniAgentAvailabilityResult> ListAvailabilityAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Sets an agent's receive status (<see cref="Guid.Empty"/> means the caller).</summary>
    Task<OpStatus> SetAvailabilityAsync(RequestContext context, Guid memberId, AgentAvailability availability, CancellationToken ct = default);

    /// <summary>Lets the caller take an unassigned conversation (or any conversation with the assign permission).</summary>
    Task<OpStatus> TakeConversationAsync(RequestContext context, Guid conversationId, CancellationToken ct = default);

    /// <summary>Tries to distribute one unassigned conversation; returns the chosen member or <see langword="null"/>.</summary>
    Task<MemberId?> RouteConversationAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default);

    /// <summary>Distributes queued conversations of the organization; returns how many were assigned.</summary>
    Task<int> DrainQueueAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>Adds an extra agent to conversations nobody read in time; returns how many were escalated.</summary>
    Task<int> EscalateAsync(OrganizationId organizationId, CancellationToken ct = default);
}
