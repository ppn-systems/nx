// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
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
        IRoutingStore? routing = null)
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
    internal static RoutingService CreateRoutingService(
        OmnichannelStores stores,
        IRoutingStore routing,
        IMemberDirectoryReader members,
        IOmnichannelRealtimeNotifier realtime,
        IAgentPresence presence,
        TimeProvider time,
        ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(stores);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        return new RoutingService(
            stores.Accounts,
            stores.Conversations,
            routing,
            members,
            realtime,
            presence,
            time,
            loggerFactory.CreateLogger<RoutingService>());
    }

    /// <summary>Creates the tag service.</summary>
    internal static TagService CreateTagService(
        OmnichannelStores stores,
        ITagStore tags,
        IRoutingStore routing,
        IMemberDirectoryReader members,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(stores);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        return new TagService(
            tags,
            stores.Conversations,
            routing,
            members,
            realtime,
            time,
            loggerFactory.CreateLogger<TagService>());
    }

    /// <summary>Creates the quick-reply service.</summary>
    internal static QuickReplyService CreateQuickReplyService(
        OmnichannelStores stores,
        IQuickReplyStore quickReplies,
        IStorageObjectStore storage,
        IMemberDirectoryReader members,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(stores);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        return new QuickReplyService(
            quickReplies,
            storage,
            members,
            realtime,
            time,
            loggerFactory.CreateLogger<QuickReplyService>());
    }

    /// <summary>Creates the inbox service.</summary>
    internal static InboxService CreateInboxService(
        OmnichannelStores stores,
        IInboxQueryStore inbox,
        IRoutingStore routing,
        IMemberDirectoryReader members,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(stores);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        return new InboxService(
            inbox,
            stores.Conversations,
            routing,
            members,
            realtime,
            time,
            loggerFactory.CreateLogger<InboxService>());
    }

    /// <summary>Creates the realtime audience resolver.</summary>
    internal static AudienceResolver CreateAudienceResolver(OmnichannelStores stores, IRoutingStore routing)
    {
        ArgumentNullException.ThrowIfNull(stores);

        return new AudienceResolver(stores.Conversations, routing);
    }

    /// <summary>Creates the storage media-access policy for omnichannel media.</summary>
    internal static MediaAccess CreateMediaAccess(OmnichannelStores stores, IRoutingStore routing)
    {
        ArgumentNullException.ThrowIfNull(stores);

        return new MediaAccess(stores.Media, routing);
    }
}
