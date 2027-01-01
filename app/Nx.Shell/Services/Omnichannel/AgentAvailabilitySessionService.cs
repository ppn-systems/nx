// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Routing;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>
/// Adapts the agent availability socket calls to <see cref="IAgentAvailabilityClient"/>. Stateless: the subscription
/// lives exactly as long as the caller keeps the returned <see cref="IDisposable"/>.
/// </summary>
internal sealed class AgentAvailabilitySessionService : IAgentAvailabilityClient
{
    private readonly IRoutingSocketClient _socket;

    public AgentAvailabilitySessionService(IRoutingSocketClient socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        _socket = socket;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<AgentAvailabilityItem> Agents)> ListAsync(CancellationToken ct = default)
    {
        ListAgentAvailabilityOutcome outcome = await _socket.ListAgentAvailabilityAsync(ct).ConfigureAwait(false);
        if (!outcome.IsOk)
        {
            return (outcome.Status, []);
        }

        List<AgentAvailabilityItem> items = new(outcome.Agents.Count);
        foreach (AgentAvailabilitySnapshot row in outcome.Agents)
        {
            items.Add(Map(row));
        }

        return (outcome.Status, items);
    }

    /// <inheritdoc />
    public Task<OpStatus> SetOwnAsync(AgentAvailability availability, CancellationToken ct = default)
        => _socket.SetAgentAvailabilityAsync(Guid.Empty, availability, ct);

    /// <inheritdoc />
    public IDisposable Subscribe(Action<AgentAvailabilityItem> onChanged)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        return _socket.SubscribeAgentAvailabilityChanged(row => onChanged(Map(row)));
    }

    private static AgentAvailabilityItem Map(AgentAvailabilitySnapshot row)
        => new(row.MemberId, row.Availability, row.IsOnline, row.Unreplied);
}
