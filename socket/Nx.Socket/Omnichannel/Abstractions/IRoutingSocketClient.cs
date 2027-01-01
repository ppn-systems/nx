// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Socket.Omnichannel.Routing;

namespace Nx.Socket.Omnichannel.Abstractions;

/// <summary>Conversation routing and agent availability.</summary>
public interface IRoutingSocketClient
{
    /// <summary>Lists the receive status of the caller and every routing-pool agent.</summary>
    Task<ListAgentAvailabilityOutcome> ListAgentAvailabilityAsync(CancellationToken ct = default);

    /// <summary>Sets an agent receive status; <see cref="Guid.Empty"/> targets the caller.</summary>
    Task<OpStatus> SetAgentAvailabilityAsync(Guid memberId, AgentAvailability availability, CancellationToken ct = default);

    /// <summary>Subscribes to agent availability change pushes.</summary>
    IDisposable SubscribeAgentAvailabilityChanged(Action<AgentAvailabilitySnapshot> callback);

    /// <summary>Fetches the routing settings of a channel account.</summary>
    Task<GetRoutingSettingsOutcome> GetRoutingSettingsAsync(Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Replaces the routing settings of a channel account.</summary>
    Task<OpStatus> SetRoutingSettingsAsync(RoutingSettingsSnapshot settings, bool applyNewWeightsNow, CancellationToken ct = default);

    /// <summary>Restarts the round-robin cycle of a channel account.</summary>
    Task<OpStatus> ResetRoutingCycleAsync(Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Subscribes to routing settings change hints (carries the channel account id).</summary>
    IDisposable SubscribeRoutingSettingsChanged(Action<Guid> callback);
}
