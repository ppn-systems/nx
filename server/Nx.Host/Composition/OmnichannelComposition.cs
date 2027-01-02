// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;
using Nalix.Hosting;
using Npgsql;
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Application.Omnichannel.Contacts;
using Nx.Application.Omnichannel.Polls;
using Nx.Application.Omnichannel.FollowUps;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Deals;
using Nx.Application.Omnichannel.Accounts;
using Nx.Application.Omnichannel.Conversations;
using Nx.Application.Omnichannel.Customers;
using Nx.Application.Omnichannel.Inbox;
using Nx.Application.Omnichannel.Operations;
using Nx.Application.Omnichannel.Reports;
using Nx.Application.Omnichannel.Friends;
using Nx.Application.Omnichannel.Messaging;
using Nx.Application.Omnichannel.QuickReplies;
using Nx.Application.Omnichannel.Routing;
using Nx.Application.Omnichannel.Tags;
using Nx.Application.Storage;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Polls;
using Nx.Handlers.Omnichannel;
using Nx.Handlers.Session;
using Nx.Host.Configuration;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using Nx.Infrastructure.Persistence.Omnichannel.Customers;
using Nx.Infrastructure.Persistence.Omnichannel.Friends;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Nx.Infrastructure.Persistence.Omnichannel.Polls;
using Nx.Infrastructure.Persistence.Omnichannel.Routing;
using Nx.Infrastructure.Security;

namespace Nx.Host.Composition;

/// <summary>Composes the omnichannel persistence stores and services, and maps their handlers.</summary>
internal static class OmnichannelComposition
{
    /// <summary>Creates one PostgreSQL-backed store per omnichannel persistence port.</summary>
    internal static OmnichannelStores CreateStores(NpgsqlDataSource dataSource)
    {
        return new OmnichannelStores
        {
            Accounts = new PostgresChannelAccountStore(dataSource),
            Proxies = new PostgresEgressProxyStore(dataSource),
            Commands = new PostgresConnectorCommandStore(dataSource),
            InboundEvents = new PostgresInboundEventStore(dataSource),
            InboundMessages = new PostgresInboundMessageStore(dataSource),
            Conversations = new PostgresConversationStore(dataSource),
            Messages = new PostgresChannelMessageStore(dataSource),
            OutboundMessages = new PostgresOutboundMessageStore(dataSource),
            ReactionJobs = new PostgresReactionJobStore(dataSource),
            Media = new PostgresMediaObjectStore(dataSource),
            Markers = new PostgresConversationMarkerStore(dataSource),
            GroupParticipants = new PostgresGroupParticipantStore(dataSource),
            PollActions = new PostgresChannelPollActionStore(dataSource),
            FriendRequests = new PostgresChannelFriendRequestStore(dataSource),
            FriendInvites = new PostgresChannelFriendInviteStore(dataSource),
            CareReports = new PostgresCareReportStore(dataSource),
            CustomerList = new PostgresCustomerListStore(dataSource),
            CustomerBook = new PostgresCustomerBookStore(dataSource),
            InboxFilters = new PostgresInboxFilterStore(dataSource),
        };
    }

    /// <summary>Creates the routing persistence ports backed by one PostgreSQL data source.</summary>
    internal static RoutingStores CreateRoutingStores(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        return new RoutingStores
        {
            Settings = new PostgresRoutingSettingsStore(dataSource),
            Availability = new PostgresAgentAvailabilityStore(dataSource),
            AutoAssign = new PostgresAutoAssignStore(dataSource),
            Queue = new PostgresRoutingQueueStore(dataSource),
        };
    }

    private static readonly Action<ILogger, Exception?> s_pageTokenKeyMalformed = LoggerMessage.Define(
        LogLevel.Warning,
        new EventId(2211, "PageTokenKeyMalformed"),
        "NX_PAGE_TOKEN_KEY is set but is not the base64 of exactly 32 bytes: connecting accounts linked by access token is unavailable.");

    private static readonly Action<ILogger, Exception?> s_pageTokenKeyMissing = LoggerMessage.Define(
        LogLevel.Information,
        new EventId(2230, "PageTokenKeyMissing"),
        "NX_PAGE_TOKEN_KEY is not set: connecting accounts linked by access token is unavailable.");

    /// <summary>
    /// Builds the Page token protector from the base64 master key. Returns <see langword="null"/> when the key is absent or
    /// malformed (connect then answers <c>Unavailable</c>) and logs that once, without the value.
    /// </summary>
    internal static IPageTokenProtector? CreatePageTokenProtector(string? base64Key, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        if (string.IsNullOrWhiteSpace(base64Key))
        {
            s_pageTokenKeyMissing(logger, null);
            return null;
        }

        if (ChaChaPageTokenProtector.TryCreate(base64Key, out ChaChaPageTokenProtector? protector))
        {
            return protector;
        }

        s_pageTokenKeyMalformed(logger, null);
        return null;
    }

    private static readonly Action<ILogger, Exception?> s_channelProxyKeyMalformed = LoggerMessage.Define(
        LogLevel.Warning,
        new EventId(2235, "ChannelProxyKeyMalformed"),
        "NX_CHANNEL_PROXY_KEY is set but is not the base64 of exactly 32 bytes: proxy credentials cannot be saved.");

    private static readonly Action<ILogger, Exception?> s_channelProxyKeyMissing = LoggerMessage.Define(
        LogLevel.Information,
        new EventId(2236, "ChannelProxyKeyMissing"),
        "NX_CHANNEL_PROXY_KEY is not set: proxy credentials cannot be saved; a proxy without credentials still works.");

    /// <summary>
    /// Builds the proxy credential protector from the base64 master key. Returns <see langword="null"/> when the key is
    /// absent or malformed and logs that once, without the value.
    /// </summary>
    internal static IProxyCredentialProtector? CreateProxyCredentialProtector(string? base64Key, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        if (string.IsNullOrWhiteSpace(base64Key))
        {
            s_channelProxyKeyMissing(logger, null);
            return null;
        }

        if (ChaChaProxyCredentialProtector.TryCreate(base64Key, out ChaChaProxyCredentialProtector? protector))
        {
            return protector;
        }

        s_channelProxyKeyMalformed(logger, null);
        return null;
    }

    private static readonly Action<ILogger, Exception?> s_serverCountryMalformed = LoggerMessage.Define(
        LogLevel.Warning,
        new EventId(2240, "ServerCountryMalformed"),
        "NX_SERVER_COUNTRY is set but is not two letters: the server's country is unknown and no proxy is advised.");

    private static readonly Action<ILogger, Exception?> s_serverCountryMissing = LoggerMessage.Define(
        LogLevel.Information,
        new EventId(2242, "ServerCountryMissing"),
        "NX_SERVER_COUNTRY is not set: the server's country is unknown and no proxy is advised.");

    /// <summary>
    /// Reads the two letters of the server's country, in upper case. Returns an empty text, which means unknown, when the
    /// value is absent or malformed, and logs that once, without the value.
    /// </summary>
    internal static string ResolveServerCountry(string? raw, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        string value = raw?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            s_serverCountryMissing(logger, null);
            return string.Empty;
        }

        if (value.Length == 2 && char.IsAsciiLetter(value[0]) && char.IsAsciiLetter(value[1]))
        {
            return value.ToUpperInvariant();
        }

        s_serverCountryMalformed(logger, null);
        return string.Empty;
    }

    /// <summary>Creates the omnichannel services and their collaborator graph from the store ports they use.</summary>
    internal static OmnichannelServices CreateOmnichannelServices(
        OmnichannelStores stores,
        IMemberDirectoryReader memberDirectory,
        IConversationRealtimeNotifier realtime,
        TimeProvider time,
        ILogger logger,
        RoutingStores routing,
        IPageTokenProtector? pageTokens,
        IAccessTokenAccountStore tokenAccountStore,
        ChannelPollSettings? polls = null,
        ChannelFriendAnswerSettings? friendAnswers = null)
    {
        ArgumentNullException.ThrowIfNull(stores);
        ArgumentNullException.ThrowIfNull(routing);

        CallerAccessGuard guard = new(memberDirectory, stores.Conversations);
        ConversationEventPublisher publisher = new(stores.Conversations, realtime, logger);

        ChannelAccountService accounts = new(stores.Accounts, stores.Commands, guard, time, logger, tokenAccountStore, stores.Proxies, polls, friendAnswers);
        AccessTokenAccountService tokenAccounts = new(stores.Accounts, tokenAccountStore, pageTokens, guard, time, logger);
        ConversationSyncService sync = new(stores.Conversations, stores.Messages, stores.GroupParticipants, guard);
        ConversationHistoryService history = new(stores.Messages, stores.Accounts, stores.Commands, guard, time);
        ChannelAccountManagerService accountManager = new(stores.Accounts, memberDirectory, guard, time, logger);
        ConversationAssignmentService assignment = new(stores.Conversations, stores.Accounts, memberDirectory, guard, publisher);
        ConversationMarkerService markers = new(stores.Markers, stores.Conversations, stores.Accounts, guard, realtime, logger, time);
        MediaAccess mediaAccess = new(stores.Media, routing.Settings);
        OutboundMessageService outbound = new(
            stores.Conversations,
            stores.Messages,
            stores.OutboundMessages,
            stores.Media,
            stores.Accounts,
            routing.AutoAssign,
            mediaAccess,
            guard,
            publisher,
            logger,
            stores.GroupParticipants,
            time);
        ChannelMessageActionService actions = new(
            stores.Conversations,
            stores.Messages,
            stores.ReactionJobs,
            stores.Accounts,
            stores.Commands,
            guard,
            time);
        ChannelOperationService operations = new(
            stores.Accounts,
            stores.Commands,
            stores.Messages,
            guard,
            time);

        return new OmnichannelServices
        {
            Accounts = accounts,
            AccountManager = accountManager,
            TokenAccounts = tokenAccounts,
            Sync = sync,
            History = history,
            Assignment = assignment,
            Markers = markers,
            Outbound = outbound,
            MessageActions = actions,
            Operations = operations,
        };
    }

    /// <summary>Creates the routing service.</summary>
    internal static RoutingService CreateRoutingService(
        OmnichannelStores stores,
        RoutingStores routing,
        IMemberDirectoryReader members,
        IConversationRealtimeNotifier realtime,
        IRoutingRealtimeNotifier routingRealtime,
        IAgentPresence presence,
        ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(stores);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        ILogger<RoutingService> logger = loggerFactory.CreateLogger<RoutingService>();
        RoutingEventPublisher events = new(new ConversationEventPublisher(stores.Conversations, realtime, logger), routingRealtime, logger);

        RoutingEngine engine = new(
            stores.Conversations,
            routing.Settings,
            routing.Availability,
            routing.AutoAssign,
            routing.Queue,
            members,
            presence,
            events,
            logger);
        RoutingSettingsService settings = new(stores.Accounts, routing.Settings, members, events);
        AgentAvailabilityService availability = new(
            stores.Accounts,
            routing.Settings,
            routing.Availability,
            members,
            presence,
            engine,
            events);
        return new RoutingService(settings, availability, engine);
    }

    /// <summary>Adds the omnichannel services to <paramref name="services"/>.</summary>
    internal static HostServices Compose(
        HostServices services,
        HostRealtime realtime,
        HostOptions options,
        PostgresStores stores,
        IPageTokenProtector? pageTokens,
        IProxyCredentialProtector? proxyProtector,
        string serverCountry,
        IMemberPermissionResolver permissions,
        ILoggerFactory loggerFactory)
    {
        OmnichannelStores omnichannel = stores.Omnichannel;
        OmnichannelNotifiers notifiers = realtime.Notifiers;
        CallerAccessGuard guard = new(stores.Members, omnichannel.Conversations);
        return services with
        {
            Omnichannel = CreateOmnichannelServices(
                omnichannel,
                stores.Members,
                notifiers.Conversations,
                TimeProvider.System,
                loggerFactory.CreateLogger("Nx.Application.Omnichannel"),
                stores.Routing,
                pageTokens,
                stores.AccessTokenAccounts,
                options.ChannelPolls,
                options.FriendAnswers),
            OmnichannelRouting = CreateRoutingService(
                omnichannel,
                stores.Routing,
                stores.Members,
                notifiers.Conversations,
                notifiers.Routing,
                new ConnectionRegistryAgentPresence(realtime.Registry),
                loggerFactory),
            OmnichannelTags = new TagService(
                stores.Tags,
                stores.Inbox,
                stores.Members,
                notifiers.Conversations,
                notifiers.Catalogs,
                TimeProvider.System,
                loggerFactory.CreateLogger<TagService>()),
            OmnichannelDeals = new DealService(
                stores.Deals,
                stores.Inbox,
                stores.Members,
                notifiers.Deals,
                TimeProvider.System,
                loggerFactory.CreateLogger<DealService>()),
            OmnichannelDealPipelines = new DealPipelineService(
                stores.DealStages,
                stores.DealPipelines,
                stores.Members,
                notifiers.Deals,
                TimeProvider.System,
                loggerFactory.CreateLogger<DealPipelineService>()),
            OmnichannelQuickReplies = new QuickReplyService(
                stores.QuickReplies,
                stores.StorageObjects,
                stores.Members,
                notifiers.Catalogs,
                TimeProvider.System,
                loggerFactory.CreateLogger<QuickReplyService>()),
            OmnichannelContacts = new ContactService(
                stores.Inbox,
                stores.Members,
                notifiers.Contacts,
                notifiers.Deals,
                notifiers.FollowUps,
                TimeProvider.System,
                loggerFactory.CreateLogger<ContactService>()),
            OmnichannelFollowUps = new FollowUpService(
                stores.FollowUps,
                stores.Inbox,
                omnichannel.Conversations,
                stores.Members,
                permissions,
                notifiers.FollowUps,
                TimeProvider.System,
                loggerFactory.CreateLogger<FollowUpService>()),
            OmnichannelFriendRequests = new ChannelFriendRequestService(
                omnichannel.Accounts,
                omnichannel.FriendRequests,
                omnichannel.Commands,
                stores.Identity.AuditWriter,
                guard,
                options.FriendRequests,
                omnichannel.FriendInvites,
                TimeProvider.System,
                loggerFactory.CreateLogger<ChannelFriendRequestService>()),
            OmnichannelFriendInvites = new ChannelFriendInviteService(
                omnichannel.Messages,
                omnichannel.Accounts,
                omnichannel.FriendRequests,
                omnichannel.FriendInvites,
                stores.Identity.AuditWriter,
                guard,
                options.FriendAnswers,
                TimeProvider.System,
                loggerFactory.CreateLogger<ChannelFriendInviteService>()),
            OmnichannelPolls = new ChannelPollService(
                omnichannel.Messages,
                omnichannel.Accounts,
                omnichannel.Commands,
                omnichannel.PollActions,
                guard,
                options.ChannelPolls,
                TimeProvider.System),
            OmnichannelPollActions = new ChannelPollActionService(
                omnichannel.Messages,
                omnichannel.Accounts,
                omnichannel.PollActions,
                stores.Identity.AuditWriter,
                guard,
                options.ChannelPolls,
                TimeProvider.System),
            OmnichannelProxies = new EgressProxyService(omnichannel.Proxies, omnichannel.Accounts, proxyProtector, guard, TimeProvider.System, serverCountry),
            CareReports = new CareReportService(stores.Members, omnichannel.CareReports),
            CustomerList = new CustomerListService(omnichannel.CustomerList, stores.Members, TimeProvider.System),
            CustomerBook = new CustomerBookService(
                omnichannel.CustomerBook,
                stores.Inbox,
                stores.Members,
                stores.Identity.AuditWriter,
                TimeProvider.System),
            InboxFilters = new InboxFilterService(omnichannel.InboxFilters, guard),
        };
    }

    /// <summary>Maps the handlers of this area; a null member of <paramref name="services"/> maps nothing.</summary>
    internal static void MapHandlers(INetworkApplicationBuilder builder, ConnectionRegistry registry, HostServices services)
    {
        if (services.Omnichannel is { } omnichannel)
        {
            _ = builder.MapHandlers(() => new OmnichannelAccountHandlers(omnichannel.Accounts, omnichannel.AccountManager, omnichannel.TokenAccounts, registry));
            _ = builder.MapHandlers(() => new OmnichannelConversationHandlers(omnichannel.Sync, omnichannel.Outbound, omnichannel.Assignment, omnichannel.Markers, omnichannel.MessageActions, registry));
            _ = builder.MapHandlers(() => new OmnichannelMessageActionHandlers(omnichannel.MessageActions, registry));
            _ = builder.MapHandlers(() => new OmnichannelGroupParticipantHandlers(omnichannel.Sync, registry));
            _ = builder.MapHandlers(() => new OmnichannelHistoryHandlers(omnichannel.History, registry));
            _ = builder.MapHandlers(() => new OmnichannelOperationHandlers(omnichannel.Operations, registry));
        }

        if (services.CareReports is { } careReportService)
        {
            _ = builder.MapHandlers(() => new OmnichannelReportHandlers(careReportService, registry));
        }

        if (services.OmnichannelRouting is { } omniRoutingService)
        {
            _ = builder.MapHandlers(() => new OmnichannelRoutingHandlers(omniRoutingService, registry));
        }

        if (services.OmnichannelProxies is { } omniProxyService)
        {
            _ = builder.MapHandlers(() => new EgressProxyHandlers(omniProxyService, registry));
        }

        if (services.OmnichannelTags is { } omniTagService)
        {
            _ = builder.MapHandlers(() => new OmnichannelTagHandlers(omniTagService, registry));
        }

        if (services is { OmnichannelDeals: { } omniDealService, OmnichannelDealPipelines: { } omniDealPipelineService })
        {
            _ = builder.MapHandlers(() => new OmnichannelDealHandlers(omniDealService, omniDealPipelineService, registry));
        }

        if (services.OmnichannelQuickReplies is { } omniQuickReplyService)
        {
            _ = builder.MapHandlers(() => new OmnichannelQuickReplyHandlers(omniQuickReplyService, registry));
        }

        if (services.OmnichannelContacts is { } contactService)
        {
            _ = builder.MapHandlers(() => new OmnichannelContactHandlers(contactService, registry));
        }

        if (services.OmnichannelFollowUps is { } followUpService)
        {
            _ = builder.MapHandlers(() => new OmnichannelFollowUpHandlers(followUpService, registry));
        }

        if (services.CustomerList is { } customerListService)
        {
            _ = builder.MapHandlers(() => new OmnichannelCustomerHandlers(customerListService, registry));
        }

        if (services.CustomerBook is { } customerBookService)
        {
            _ = builder.MapHandlers(() => new OmnichannelCustomerBookHandlers(customerBookService, registry));
        }

        if (services.InboxFilters is { } inboxFilterService)
        {
            _ = builder.MapHandlers(() => new OmnichannelInboxFilterHandlers(inboxFilterService, registry));
        }

        if (services.OmnichannelPolls is { } pollService && services.OmnichannelPollActions is { } pollActionService)
        {
            _ = builder.MapHandlers(() => new OmnichannelPollHandlers(pollService, pollActionService, registry));
        }

        if (services.OmnichannelFriendRequests is { } friendService)
        {
            _ = builder.MapHandlers(() => new OmnichannelFriendRequestHandlers(friendService, registry));
        }

        if (services.OmnichannelFriendInvites is { } inviteService)
        {
            _ = builder.MapHandlers(() => new OmnichannelFriendInviteHandlers(inviteService, registry));
        }
    }
}
