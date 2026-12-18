// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Storage;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Accounts;
using Nx.Application.Omnichannel.Conversations;
using Nx.Application.Omnichannel.Inbox;
using Nx.Application.Omnichannel.Messaging;
using Nx.Application.Omnichannel.QuickReplies;
using Nx.Application.Omnichannel.Routing;
using Nx.Application.Omnichannel.Tags;
using Nx.Application.Storage;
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

    /// <summary>Creates the omnichannel service facade and its injected collaborator graph from the store ports they use.</summary>
    internal static OmnichannelService CreateOmnichannelService(
        OmnichannelStores stores,
        IMemberDirectoryReader memberDirectory,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        ILogger<OmnichannelService> logger,
        IOmniRoutingStore? routing = null)
    {
        ArgumentNullException.ThrowIfNull(stores);

        CallerAccessGuard guard = new(memberDirectory, stores.Conversations, routing);
        ConversationEventPublisher publisher = new(stores.Conversations, realtime, logger);

        ChannelAccountService accounts = new(stores.Accounts, stores.Commands, guard, time, logger);
        ConversationSyncService sync = new(stores.Conversations, stores.Messages, guard);
        ConversationWorkflowService workflow = new(stores.Conversations, memberDirectory, guard, publisher);
        OutboundMessageService outbound = new(
            stores.Conversations,
            stores.Messages,
            stores.OutboundMessages,
            stores.Media,
            stores.Accounts,
            routing,
            guard,
            publisher,
            logger);
        MessageActionService actions = new(
            stores.Conversations,
            stores.Messages,
            stores.MessageActions,
            stores.Accounts,
            stores.Commands,
            guard,
            time);

        return new OmnichannelService(accounts, sync, workflow, outbound, actions);
    }

    /// <summary>Creates the routing service.</summary>
    internal static OmniRoutingService CreateRoutingService(
        OmnichannelStores stores,
        IOmniRoutingStore routing,
        IMemberDirectoryReader members,
        IOmnichannelRealtimeNotifier realtime,
        IOmniPresence presence,
        TimeProvider time,
        ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(stores);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        return new OmniRoutingService(
            stores.Accounts,
            stores.Conversations,
            routing,
            members,
            realtime,
            presence,
            time,
            loggerFactory.CreateLogger<OmniRoutingService>());
    }

    /// <summary>Creates the tag service.</summary>
    internal static OmniTagService CreateTagService(
        OmnichannelStores stores,
        IOmniTagStore tags,
        IOmniRoutingStore routing,
        IMemberDirectoryReader members,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(stores);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        return new OmniTagService(
            tags,
            stores.Conversations,
            routing,
            members,
            realtime,
            time,
            loggerFactory.CreateLogger<OmniTagService>());
    }

    /// <summary>Creates the quick-reply service.</summary>
    internal static OmniQuickReplyService CreateQuickReplyService(
        OmnichannelStores stores,
        IOmniQuickReplyStore quickReplies,
        IStorageObjectStore storage,
        IMemberDirectoryReader members,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(stores);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        return new OmniQuickReplyService(
            quickReplies,
            storage,
            members,
            realtime,
            time,
            loggerFactory.CreateLogger<OmniQuickReplyService>());
    }

    /// <summary>Creates the inbox service.</summary>
    internal static OmniInboxService CreateInboxService(
        OmnichannelStores stores,
        IOmniInboxQueryStore inbox,
        IOmniRoutingStore routing,
        IMemberDirectoryReader members,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(stores);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        return new OmniInboxService(
            inbox,
            stores.Conversations,
            routing,
            members,
            realtime,
            time,
            loggerFactory.CreateLogger<OmniInboxService>());
    }

    /// <summary>Creates the realtime audience resolver.</summary>
    internal static OmniAudienceResolver CreateAudienceResolver(OmnichannelStores stores, IOmniRoutingStore routing)
    {
        ArgumentNullException.ThrowIfNull(stores);

        return new OmniAudienceResolver(stores.Conversations, routing);
    }

    /// <summary>Creates the storage media-access policy for omnichannel media.</summary>
    internal static OmniMediaAccess CreateMediaAccess(OmnichannelStores stores, IOmniRoutingStore routing)
    {
        ArgumentNullException.ThrowIfNull(stores);

        return new OmniMediaAccess(stores.Media, routing);
    }
}
