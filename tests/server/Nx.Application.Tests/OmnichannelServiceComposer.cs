// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Accounts;
using Nx.Application.Omnichannel.Conversations;
using Nx.Application.Omnichannel.Messaging;
using Nx.Application.Storage;
using Nx.Server.TestDoubles;

namespace Nx.Application.Tests;

/// <summary>Builds an <see cref="OmnichannelService"/> whose store ports are all backed by one in-memory store.</summary>
internal static class OmnichannelServiceComposer
{
    /// <summary>Creates the service with <paramref name="store"/> behind every store port.</summary>
    internal static OmnichannelService Create(
        InMemoryOmnichannelStore store,
        IMemberDirectoryReader memberDirectory,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        InMemoryRoutingStore routing)
    {
        CallerAccessGuard guard = new(memberDirectory, store, routing);
        ConversationEventPublisher publisher = new(store, realtime, NullLogger<OmnichannelService>.Instance);

        ChannelAccountService accounts = new(store, store, guard, time, NullLogger<OmnichannelService>.Instance);
        ConversationSyncService sync = new(store, store, guard);
        ChannelAccountManagerService accountManager = new(store, memberDirectory, guard, time, NullLogger<OmnichannelService>.Instance);
        ConversationWorkflowService workflow = new(store, store, memberDirectory, guard, publisher);
        MediaAccess mediaAccess = new(store, routing);
        OutboundMessageService outbound = new(store, store, store, store, store, routing, mediaAccess, guard, publisher, NullLogger<OmnichannelService>.Instance);
        MessageActionService actions = new(store, store, store, store, store, guard, time);

        return new OmnichannelService(accounts, accountManager, sync, workflow, outbound, actions);
    }
}
