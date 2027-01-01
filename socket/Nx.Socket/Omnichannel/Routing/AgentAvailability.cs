// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Routing;

namespace Nx.Socket.Omnichannel.Routing;

/// <summary>Client snapshot of one agent's receive status and load.</summary>
public sealed record AgentAvailabilitySnapshot(Guid MemberId, AgentAvailability Availability, bool IsOnline, int Unreplied);

/// <summary>Client outcome of <c>ListAgentAvailability</c>.</summary>
public sealed record ListAgentAvailabilityOutcome(OpStatus Status, IReadOnlyList<AgentAvailabilitySnapshot> Agents)
{
    /// <summary>Gets a value indicating whether the list succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
