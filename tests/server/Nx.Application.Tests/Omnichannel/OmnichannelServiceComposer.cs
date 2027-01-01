// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Accounts;
using Nx.Application.Omnichannel.Conversations;
using Nx.Application.Omnichannel.Messaging;
using Nx.Application.Storage;
using Nx.Server.TestDoubles.Omnichannel;

namespace Nx.Application.Tests.Omnichannel;

/// <summary>Builds an <see cref="OmnichannelService"/> whose store ports are all backed by one in-memory store.</summary>
internal static class OmnichannelServiceComposer
{
    /// <summary>Creates the service with <paramref name="store"/> behind every store port.</summary>
    internal static OmnichannelService Create(
        InMemoryOmnichannelStore store,
        IMemberDirectoryReader memberDirectory,
        IConversationRealtimeNotifier realtime,
        TimeProvider time,
        InMemoryRoutingStore routing,
        IPageTokenProtector? pageTokens = null,
        ILogger? logger = null,
        IOutboundMessageStore? outboundStore = null)
    {
        ILogger log = logger ?? NullLogger<OmnichannelService>.Instance;
        CallerAccessGuard guard = new(memberDirectory, store);
        ConversationEventPublisher publisher = new(store, realtime, log);

        ChannelAccountService accounts = new(store, store, guard, time, log, store, store);
        ConversationSyncService sync = new(store, store, new InMemoryGroupParticipantStore(store), guard);
        ConversationHistoryService history = new(store, store, store, guard, time);
        ChannelAccountManagerService accountManager = new(store, memberDirectory, guard, time, log);
        ConversationAssignmentService workflow = new(store, store, memberDirectory, guard, publisher);
        MediaAccess mediaAccess = new(store, routing);
        OutboundMessageService outbound = new(store, store, outboundStore ?? store, store, store, routing, mediaAccess, guard, publisher, log, new InMemoryGroupParticipantStore(store), time);
        ChannelMessageActionService actions = new(store, store, store, store, store, guard, time);

        AccessTokenAccountService tokenAccounts = new(store, store, pageTokens, guard, time, log);
        ConversationMarkerService markers = new(new InMemoryConversationMarkerStore(store, store), store, store, guard, realtime, log, time);

        return new OmnichannelService(accounts, accountManager, sync, history, workflow, outbound, actions, tokenAccounts, markers);
    }
}
