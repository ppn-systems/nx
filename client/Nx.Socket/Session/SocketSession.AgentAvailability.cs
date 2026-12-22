// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing.C2S;
using Nx.Contracts.Omnichannel.Routing.S2C;
using Nx.Socket.Omnichannel;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <inheritdoc />
    public Task<ListAgentAvailabilityOutcome> ListAgentAvailabilityAsync(CancellationToken ct = default)
        => this.RequestPooledAsync<ListAgentAvailability, ListAgentAvailabilityReply, ListAgentAvailabilityOutcome>(
            static _ => { },
            static reply => new ListAgentAvailabilityOutcome(reply.Status, CopyAgentAvailability(reply.Agents)),
            ct);

    /// <inheritdoc />
    public Task<OpStatus> SetAgentAvailabilityAsync(Guid memberId, AgentAvailability availability, CancellationToken ct = default)
        => this.SendMutationAsync<SetAgentAvailability>(req => PopulateSetAgentAvailability(req, memberId, availability), ct);

    /// <inheritdoc />
    public IDisposable SubscribeAgentAvailabilityChanged(Action<AgentAvailabilitySnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<AgentAvailabilityChangedEvent>(pkt => callback(CopyAgentAvailability(pkt.Agent)));
    }

    internal static void PopulateSetAgentAvailability(SetAgentAvailability req, Guid memberId, AgentAvailability availability)
    {
        req.MemberId = memberId;
        req.Availability = availability;
    }

    internal static AgentAvailabilitySnapshot CopyAgentAvailability(AgentAvailabilityWire wire)
        => new(wire.MemberId, wire.Availability, wire.IsOnline, wire.Unreplied);

    internal static AgentAvailabilitySnapshot[] CopyAgentAvailability(AgentAvailabilityWire[]? wire)
    {
        if (wire is not { Length: > 0 })
        {
            return [];
        }

        List<AgentAvailabilitySnapshot> rows = new(wire.Length);
        foreach (AgentAvailabilityWire row in wire)
        {
            if (row is not null)
            {
                rows.Add(CopyAgentAvailability(row));
            }
        }

        return [.. rows];
    }
}
