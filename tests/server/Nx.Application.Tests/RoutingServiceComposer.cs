// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Application.Omnichannel.Routing;
using Nx.Server.TestDoubles;

namespace Nx.Application.Tests;

/// <summary>Builds the injected routing collaborator graph over the in-memory test doubles.</summary>
internal static class RoutingServiceComposer
{
    /// <summary>Creates the routing facade with <paramref name="store"/> and <paramref name="routing"/> behind every port.</summary>
    internal static RoutingService Create(
        InMemoryOmnichannelStore store,
        InMemoryRoutingStore routing,
        IMemberDirectoryReader members,
        IOmnichannelRealtimeNotifier realtime,
        IAgentPresence presence,
        TimeProvider time)
    {
        ILogger<RoutingService> logger = NullLogger<RoutingService>.Instance;
        RoutingAccessGuard guard = new(members);
        RoutingEventPublisher events = new(store, realtime, logger);

        RoutingEngine engine = new(store, routing, routing, routing, routing, members, presence, events, time, logger);
        RoutingSettingsService settings = new(store, routing, members, guard, events);
        AgentAvailabilityService availability = new(store, routing, routing, members, presence, engine, guard, events);
        ConversationTakeService take = new(store, routing, routing, guard, events);

        return new RoutingService(settings, availability, take, engine);
    }
}
