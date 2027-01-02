// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;
using Nalix.Hosting;
using Nalix.Hosting.Protocols;
using Nalix.Network.Connections;
using Nalix.Network.Options;
using Nalix.Runtime.Groups;
using Nalix.Runtime.Handlers;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Identity.People;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Contacts;
using Nx.Abstractions.Omnichannel.Friends;
using Nx.Abstractions.Omnichannel.Inbox;
using Nx.Abstractions.Omnichannel.Polls;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Push;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Storage;
using Nx.Handlers.Omnichannel;
using Nx.Handlers.Protocol;
using Nx.Handlers.Realtime;
using Nx.Handlers.Session;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Internal;

namespace Nx.Host;

/// <summary>
/// Configures Nalix hosting, WebSocket transport, middleware pipeline, and packet handlers for <c>Nx.Host</c>.
/// </summary>
internal static class Startup
{
    internal static HostRuntime BuildHost(
        HostOptions options,
        ILogger logger,
        Func<IRealtimePublisher, IdentityServices>? identityFactory = null,
        Action<INetworkApplicationBuilder>? configureExtraHandlers = null,
        IStorageService? storageService = null,
        IStorageUsageService? storageUsageService = null,
        IFileLibraryService? fileLibraryService = null,
        Func<OmnichannelNotifiers, OmnichannelServices>? omnichannelFactory = null,
        Func<OmnichannelNotifiers, IAgentPresence, IRoutingService>? omniRoutingFactory = null,
        IAudienceResolver? omniAudienceResolver = null,
        Func<OmnichannelNotifiers, ITagService>? omniTagFactory = null,
        Func<OmnichannelNotifiers, IQuickReplyService>? omniQuickReplyFactory = null,
        IPushDeviceService? pushDeviceService = null,
        IAuditLogService? auditLogService = null,
        Func<IRealtimePublisher, IMemberAdminService>? memberAdminFactory = null,
        Func<OmnichannelNotifiers, IContactService>? omniInboxFactory = null,
        IPrivacyNoticeService? privacyNoticeService = null,
        Func<IRealtimePublisher, IRoomPresenceNotifier, ChatServices>? chatFactory = null,
        Func<IRealtimePublisher, IDataSubjectService>? dataSubjectFactory = null,
        Func<IRealtimePublisher, IOrganizationUnitService>? organizationUnitFactory = null,
        Func<IOrganizationRealtimeNotifier, IOrganizationSettingsService>? organizationSettingsFactory = null,
        Func<IChannelFriendRequestService>? omniFriendRequestFactory = null,
        Func<IEgressProxyService>? omniProxyFactory = null,
        Action<OmnichannelNotifiers>? omniNotifiersCreated = null,
        ICareReportService? careReportService = null,
        Func<IAnnouncementRealtimeNotifier, IAnnouncementService>? announcementFactory = null,
        ILocalDataKeyShareService? localDataKeyShareService = null,
        Func<OmnichannelNotifiers, IDealService>? omniDealFactory = null,
        Func<OmnichannelNotifiers, IDealPipelineService>? omniDealPipelineFactory = null,
        Func<OmnichannelNotifiers, IMemberPermissionResolver, IFollowUpService>? omniFollowUpFactory = null,
        IStaffRecordService? staffRecordService = null,
        IPeopleService? peopleService = null,
        IStaffReminderService? staffReminderService = null,
        IStaffFileService? staffFileService = null,
        ICustomerListService? customerListService = null,
        IInboxFilterService? inboxFilterService = null,
        ICustomerBookService? customerBookService = null,
        Func<IChannelPollService>? omniPollFactory = null,
        Func<IChannelPollActionService>? omniPollActionFactory = null,
        Func<IChannelFriendInviteService>? omniFriendInviteFactory = null,
        Func<IRealtimePublisher, OmnichannelNotifiers, IMemberPermissionResolver, IFileDeletionService>? fileDeletionFactory = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        if (options.WebSocketAllowedOrigins.Count == 0
            && (string.Equals(options.EnvironmentName, "Production", StringComparison.OrdinalIgnoreCase)
                || string.Equals(options.EnvironmentName, "Staging", StringComparison.OrdinalIgnoreCase)))
        {
            logger.AllowedOriginsNotConfigured(HostOptions.AllowedOriginsVariable);
        }

        // Nalix reads the trusted-proxy list when the connection guard is created, so the file must exist before the hub.
        options.ClientAddress.WriteTrustedProxiesFile(Nalix.Environment.IO.Directories.ConfigurationDirectory);

        ConnectionHub connectionHub = new();
        InMemoryGroupStore groupStore = new();
        GroupMembershipObserver groupObserver = new(connectionHub, groupStore);

        Action<ulong>? onConnectionRemoved = null;
        ConnectionRegistry registry = new(connectionHub, id => onConnectionRemoved?.Invoke(id));
        RealtimeCollaborators collaborators = RealtimeCollaborators.Create(connectionHub, connectionHub, groupStore, registry, omniAudienceResolver, logger);
        RealtimePublisher realtimePublisher = new(collaborators);

        OmnichannelNotifiers notifiers = new(
            collaborators.Conversations,
            collaborators.Contacts,
            collaborators.FollowUps,
            collaborators.Catalogs,
            collaborators.Routing,
            collaborators.ChannelAccounts,
            collaborators.Deals);
        omniNotifiersCreated?.Invoke(notifiers);

        IdentityServices? identityServices = null;
        if (identityFactory is not null)
        {
            identityServices = identityFactory(realtimePublisher);
            onConnectionRemoved = identityServices.OnConnectionRemoved;
        }

        ChatServices? chatServices = chatFactory?.Invoke(realtimePublisher, collaborators.Presence);
        OmnichannelServices? omnichannelServices = omnichannelFactory?.Invoke(notifiers);
        IMemberAdminService? memberAdminService = memberAdminFactory is not null ? memberAdminFactory(realtimePublisher) : null;
        IOrganizationUnitService? organizationUnitService = organizationUnitFactory is not null ? organizationUnitFactory(realtimePublisher) : null;
        IOrganizationSettingsService? organizationSettingsService = organizationSettingsFactory?.Invoke(collaborators.Organization);
        IAnnouncementService? announcementService = announcementFactory?.Invoke(collaborators.Announcements);
        IRoutingService? omniRoutingService = omniRoutingFactory is not null
            ? omniRoutingFactory(notifiers, new ConnectionRegistryAgentPresence(registry))
            : null;
        ITagService? omniTagService = omniTagFactory is not null ? omniTagFactory(notifiers) : null;
        IDealService? omniDealService = omniDealFactory is not null ? omniDealFactory(notifiers) : null;
        IDealPipelineService? omniDealPipelineService = omniDealPipelineFactory?.Invoke(notifiers);
        IQuickReplyService? omniQuickReplyService = omniQuickReplyFactory is not null ? omniQuickReplyFactory(notifiers) : null;
        IContactService? contactService = omniInboxFactory is not null ? omniInboxFactory(notifiers) : null;
        IFollowUpService? omniFollowUpService = omniFollowUpFactory is not null && identityServices is not null
            ? omniFollowUpFactory(notifiers, identityServices.PermissionResolver)
            : null;
        IChannelFriendRequestService? omniFriendRequestService = omniFriendRequestFactory?.Invoke();
        IEgressProxyService? omniProxyService = omniProxyFactory?.Invoke();
        IDataSubjectService? dataSubjectService = dataSubjectFactory is not null ? dataSubjectFactory(realtimePublisher) : null;

        IFileDeletionService? fileDeletionService = fileDeletionFactory is not null && identityServices is not null
            ? fileDeletionFactory(realtimePublisher, notifiers, identityServices.PermissionResolver)
            : null;

        HostServices services = new()
        {
            Identity = identityServices,
            Chat = chatServices,
            Storage = storageService,
            StorageUsage = storageUsageService,
            FileLibrary = fileLibraryService,
            FileDeletion = fileDeletionService,
            Omnichannel = omnichannelServices,
            CareReports = careReportService,
            CustomerList = customerListService,
            CustomerBook = customerBookService,
            InboxFilters = inboxFilterService,
            OmnichannelRouting = omniRoutingService,
            OmnichannelTags = omniTagService,
            OmnichannelDeals = omniDealService,
            OmnichannelDealPipelines = omniDealPipelineService,
            OmnichannelQuickReplies = omniQuickReplyService,
            OmnichannelContacts = contactService,
            OmnichannelFollowUps = omniFollowUpService,
            OmnichannelFriendRequests = omniFriendRequestService,
            OmnichannelFriendInvites = omniFriendInviteFactory?.Invoke(),
            OmnichannelPolls = omniPollFactory?.Invoke(),
            OmnichannelPollActions = omniPollActionFactory?.Invoke(),
            OmnichannelProxies = omniProxyService,
            PushDevices = pushDeviceService,
            AuditLog = auditLogService,
            MemberAdmin = memberAdminService,
            PrivacyNotices = privacyNoticeService,
            StaffRecords = staffRecordService,
            People = peopleService,
            StaffReminders = staffReminderService,
            StaffFiles = staffFileService,
            LocalDataKeyShares = localDataKeyShareService,
            DataSubjects = dataSubjectService,
            OrganizationUnits = organizationUnitService,
            OrganizationSettings = organizationSettingsService,
            Announcements = announcementService,
        };
        NetworkApplication app = BuildCore(options, logger, connectionHub, registry, services, realtimePublisher, configureExtraHandlers);

        return new HostRuntime
        {
            Application = app,
            ConnectionHub = connectionHub,
            GroupObserver = groupObserver,
            ConnectionRegistry = registry,
            RealtimePublisher = realtimePublisher,
        };
    }

    private static NetworkApplication BuildCore(
        HostOptions options,
        ILogger logger,
        ConnectionHub connectionHub,
        ConnectionRegistry registry,
        HostServices services,
        RealtimePublisher? realtimePublisher,
        Action<INetworkApplicationBuilder>? configureExtraHandlers)
    {
        string normalizedPath = HostOptions.NormalizeWebSocketPath(options.WebSocketPath);

        INetworkApplicationBuilder builder = NetworkApplication.CreateBuilder()
            .UseLogger(logger)
            .UseConnectionHub(connectionHub)
            .UseSessions()
            .UseGroups()
            .UseTimeSync()
            .UseSystemControl()
            .UseSecureConnections(options.CertificatePath)
            .Configure<NetworkWebSocketOptions>(o =>
            {
                o.Host = options.WebSocketHost;
                o.Port = options.WebSocketPort;
                o.Path = normalizedPath;
                o.AllowedOrigins = string.Join(',', options.WebSocketAllowedOrigins);
                o.AllowMissingOrigin = true; // Native clients send no Origin header; keep them accepted even if Nalix's default changes.
            })
            .Configure<ConnectionGuardOptions>(o => o.MaxConnections = options.MaxConnections)
            .MapHandlers(() => new WireHelloHandlers(registry));
        builder = options.ClientAddress.Apply(builder);
        builder = options.Throttling.Apply(builder, options.MaxConnections);

        if (services.Identity is not null && realtimePublisher is not null)
        {
            ResumeGateComposition.SizeFromNode(options, logger);
        }

        HandlerRegistration.Register(builder, registry, services, realtimePublisher);

        configureExtraHandlers?.Invoke(builder);

        DispatchPipeline.Configure(builder, registry, logger, services.Identity?.PermissionResolver);

        _ = builder.MapWebSocket<DefaultProtocol>()
            .OnPort(options.WebSocketPort)
            .WithPath(normalizedPath)
            .Bind();

        return builder.Build();
    }

    internal static string GetServerPublicKeyHex()
        => Convert.ToHexStringLower(HandshakeHandlers.ServerPublicKey.AsSpan());
}
