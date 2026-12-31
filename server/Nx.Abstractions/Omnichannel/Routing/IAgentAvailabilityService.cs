// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Routing;

namespace Nx.Abstractions.Omnichannel.Routing;

/// <summary>Agent availability: lists receive status, presence and workload, and sets an agent's receive status.</summary>
public interface IAgentAvailabilityService
{
    /// <summary>Lists agent availability, presence and workload.</summary>
    Task<AgentAvailabilityResult> ListAvailabilityAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Sets an agent's receive status (<see cref="Guid.Empty"/> means the caller).</summary>
    Task<OpStatus> SetAvailabilityAsync(RequestContext context, Guid memberId, AgentAvailability availability, CancellationToken ct = default);
}
