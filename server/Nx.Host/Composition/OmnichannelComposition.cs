// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Application.Omnichannel;
using Nx.Infrastructure.Persistence.Omnichannel;

namespace Nx.Host.Composition;

/// <summary>Composes the omnichannel persistence stores and the <see cref="OmnichannelService"/> collaborator graph.</summary>
internal static class OmnichannelComposition
{
    /// <summary>Creates one PostgreSQL-backed store per omnichannel persistence port.</summary>
    internal static OmnichannelStores CreateStores(NpgsqlDataSource dataSource)
    {
        return new OmnichannelStores
        {
            Registry = new PostgresChannelRegistryStore(dataSource),
            Accounts = new PostgresChannelAccountStore(dataSource),
            Commands = new PostgresConnectorCommandStore(dataSource),
            InboundEvents = new PostgresInboundEventStore(dataSource),
            InboundMessages = new PostgresInboundMessageStore(dataSource),
            Conversations = new PostgresConversationStore(dataSource),
            Messages = new PostgresMessageStore(dataSource),
            OutboundMessages = new PostgresOutboundMessageStore(dataSource),
            OutboundJobs = new PostgresOutboundJobStore(dataSource),
            MessageActions = new PostgresMessageActionStore(dataSource),
            MessageStates = new PostgresMessageStateStore(dataSource),
            Media = new PostgresMediaObjectStore(dataSource),
            ContactAvatars = new PostgresContactAvatarStore(dataSource),
        };
    }

    /// <summary>Creates the omnichannel service from the store ports it uses.</summary>
    internal static OmnichannelService CreateOmnichannelService(
        OmnichannelStores stores,
        IMemberDirectoryReader memberDirectory,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        ILogger<OmnichannelService> logger,
        IOmniRoutingStore? routing = null)
    {
        ArgumentNullException.ThrowIfNull(stores);

        return new OmnichannelService(
            stores.Accounts,
            stores.Commands,
            stores.Conversations,
            stores.Messages,
            stores.OutboundMessages,
            stores.MessageActions,
            stores.Media,
            memberDirectory,
            realtime,
            time,
            logger,
            routing);
    }
}
