// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Routing;
using Nx.Server.TestDoubles.Omnichannel;

namespace Nx.Application.Tests.Omnichannel.Routing;

/// <summary>Builds the injected routing collaborator graph over the in-memory test doubles.</summary>
internal static class RoutingServiceComposer
{
    /// <summary>Creates the routing facade with <paramref name="store"/> and <paramref name="routing"/> behind every port.</summary>
    internal static RoutingService Create(
        InMemoryOmnichannelStore store,
        InMemoryRoutingStore routing,
        IMemberDirectoryReader members,
        RecordingOmnichannelRealtimeNotifier realtime,
        IAgentPresence presence,
        TimeProvider time,
        IConversationRealtimeNotifier? conversations = null)
    {
        ILogger<RoutingService> logger = NullLogger<RoutingService>.Instance;
        RoutingEventPublisher events = new(new ConversationEventPublisher(store, conversations ?? realtime, logger), realtime, logger);

        RoutingEngine engine = new(store, routing, routing, routing, routing, members, presence, events, logger);
        RoutingSettingsService settings = new(store, routing, members, events);
        AgentAvailabilityService availability = new(store, routing, routing, members, presence, engine, events, time);

        return new RoutingService(settings, availability, engine);
    }
}
