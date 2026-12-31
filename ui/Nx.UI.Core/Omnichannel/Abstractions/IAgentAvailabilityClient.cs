// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Routing;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Agent availability calls of the signed-in member. The server stays the authority on who may set what.
/// </summary>
public interface IAgentAvailabilityClient
{
    /// <summary>Lists the caller and every routing-pool agent; the list is empty when the status is not <see cref="OpStatus.Ok"/>.</summary>
    Task<(OpStatus Status, IReadOnlyList<AgentAvailabilityItem> Agents)> ListAsync(CancellationToken ct = default);

    /// <summary>Sets the availability of the signed-in member only (never another member, never <c>Locked</c> from the client).</summary>
    Task<OpStatus> SetOwnAsync(AgentAvailability availability, CancellationToken ct = default);

    /// <summary>Subscribes to availability pushes; the callback arrives on a background thread. Dispose to unsubscribe.</summary>
    IDisposable Subscribe(Action<AgentAvailabilityItem> onChanged);
}
