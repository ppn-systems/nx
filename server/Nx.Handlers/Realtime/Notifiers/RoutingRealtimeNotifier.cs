// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing.S2C;
using Nx.Domain.Identifiers;
using Nx.Handlers.Internal;

namespace Nx.Handlers.Realtime.Notifiers;

internal sealed class RoutingRealtimeNotifier : IRoutingRealtimeNotifier
{
    private readonly RealtimeSender _sender;

    public RoutingRealtimeNotifier(RealtimeSender sender)
    {
        ArgumentNullException.ThrowIfNull(sender);
        _sender = sender;
    }

    public Task PublishRoutingSettingsChangedAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        CancellationToken ct = default)
        => _sender.ToReadersAsync<RoutingSettingsChangedEvent, Guid>(
            RealtimeOperation.RoutingSettingsChanged,
            organizationId,
            static () => PacketFactory<RoutingSettingsChangedEvent>.Acquire(),
            channelAccountId,
            static (packet, id) => packet.ChannelAccountId = id,
            ct);

    public Task PublishAgentAvailabilityChangedAsync(
        OrganizationId organizationId,
        AgentAvailabilityRow agent,
        CancellationToken ct = default)
        => _sender.ToReadersAsync<AgentAvailabilityChangedEvent, AgentAvailabilityRow>(
            RealtimeOperation.AgentAvailabilityChanged,
            organizationId,
            static () => PacketFactory<AgentAvailabilityChangedEvent>.Acquire(),
            agent,
            static (packet, row) => packet.Agent = OmnichannelWireMapper.ToWire(row),
            ct);
}
