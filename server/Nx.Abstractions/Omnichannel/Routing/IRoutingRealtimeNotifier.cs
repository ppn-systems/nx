// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Omnichannel.Routing;

/// <summary>
/// Pushes changes of routing settings and agent availability to connected agents. Implementations deliver only after the change committed
/// and are best-effort: clients converge through the sync operations.
/// </summary>
public interface IRoutingRealtimeNotifier
{
    /// <summary>Publishes a routing settings change notice to the organization's omnichannel group (ids only; clients re-read the settings).</summary>
    Task PublishRoutingSettingsChangedAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Publishes an agent availability change to the organization's omnichannel group.</summary>
    Task PublishAgentAvailabilityChangedAsync(OrganizationId organizationId, AgentAvailabilityRow agent, CancellationToken ct = default);
}
