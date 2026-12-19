// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;
using Nalix.Hosting;
using Nalix.Framework.Injection;
using Nalix.Hosting.Protocols;
using Nalix.Network.Connections;
using Nalix.Network.Options;
using Nalix.Runtime.Groups;
using Nalix.Runtime.Handlers;
using Nalix.Runtime.Middleware.Standard;
using Nalix.Runtime.Throttling;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Push;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Storage;
using Nx.Handlers.Chat;
using Nx.Handlers.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Middleware;
using Nx.Handlers.Omnichannel;
using Nx.Handlers.Push;
using Nx.Handlers.Protocol;
using Nx.Handlers.Realtime;
using Nx.Handlers.Session;
using Nx.Handlers.Storage;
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
        Func<IRealtimePublisher, (IIdentitySessionService Service, IOrganizationRbacService RbacService, Action<ulong>? OnConnectionRemoved)>? identityFactory = null,
        Action<INetworkApplicationBuilder>? configureExtraHandlers = null,
        Func<IRealtimePublisher, ChatServices>? chatFactory = null,
        IStorageService? storageService = null,
        Func<IOmnichannelRealtimeNotifier, IOmnichannelService>? omnichannelFactory = null,
        Func<IOmnichannelRealtimeNotifier, IAgentPresence, IRoutingService>? omniRoutingFactory = null,
        IAudienceResolver? omniAudienceResolver = null,
        Func<IOmnichannelRealtimeNotifier, ITagService>? omniTagFactory = null,
        Func<IOmnichannelRealtimeNotifier, IQuickReplyService>? omniQuickReplyFactory = null,
        IPushDeviceService? pushDeviceService = null,
        IAuditLogService? auditLogService = null,
        Func<IRealtimePublisher, IMemberAdminService>? memberAdminFactory = null,
        Func<IOmnichannelRealtimeNotifier, IInboxService>? omniInboxFactory = null,
        IPrivacyNoticeService? privacyNoticeService = null,
        Func<IRealtimePublisher, IRoomPresenceNotifier, ChatServices>? chatPresenceFactory = null,
        Func<IRealtimePublisher, IDataSubjectService>? dataSubjectFactory = null,
        Func<IRealtimePublisher, IOrganizationUnitService>? organizationUnitFactory = null,
        Func<IOrganizationSettingsService>? organizationSettingsFactory = null)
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

        IIdentitySessionService? identityService = null;
        IOrganizationRbacService? rbacService = null;
        if (identityFactory is not null)
        {
            (identityService, rbacService, onConnectionRemoved) = identityFactory(realtimePublisher);
        }

        ChatServices? chatServices = chatPresenceFactory is not null
            ? chatPresenceFactory(realtimePublisher, collaborators.Presence)
            : chatFactory?.Invoke(realtimePublisher);
        IOmnichannelService? omnichannelService = omnichannelFactory is not null ? omnichannelFactory(realtimePublisher) : null;
        IMemberAdminService? memberAdminService = memberAdminFactory is not null ? memberAdminFactory(realtimePublisher) : null;
        IOrganizationUnitService? organizationUnitService = organizationUnitFactory is not null ? organizationUnitFactory(realtimePublisher) : null;
        IOrganizationSettingsService? organizationSettingsService = organizationSettingsFactory?.Invoke();
        IRoutingService? omniRoutingService = omniRoutingFactory is not null
            ? omniRoutingFactory(realtimePublisher, new ConnectionRegistryAgentPresence(registry))
            : null;
        ITagService? omniTagService = omniTagFactory is not null ? omniTagFactory(realtimePublisher) : null;
        IQuickReplyService? omniQuickReplyService = omniQuickReplyFactory is not null ? omniQuickReplyFactory(realtimePublisher) : null;
        IInboxService? omniInboxService = omniInboxFactory is not null ? omniInboxFactory(realtimePublisher) : null;
        IDataSubjectService? dataSubjectService = dataSubjectFactory is not null ? dataSubjectFactory(realtimePublisher) : null;

        NetworkApplication app = BuildCore(
            options,
            logger,
            connectionHub,
            registry,
            identityService,
            rbacService,
            chatServices,
            storageService,
            omnichannelService,
            omniRoutingService,
            omniTagService,
            omniQuickReplyService,
            omniInboxService,
            realtimePublisher,
            configureExtraHandlers,
            pushDeviceService,
            auditLogService,
            memberAdminService,
            privacyNoticeService,
            dataSubjectService,
            organizationUnitService,
            organizationSettingsService);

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
        IIdentitySessionService? identityService,
        IOrganizationRbacService? rbacService,
        ChatServices? chatServices,
        IStorageService? storageService,
        IOmnichannelService? omnichannelService,
        IRoutingService? omniRoutingService,
        ITagService? omniTagService,
        IQuickReplyService? omniQuickReplyService,
        IInboxService? omniInboxService,
        RealtimePublisher? realtimePublisher,
        Action<INetworkApplicationBuilder>? configureExtraHandlers,
        IPushDeviceService? pushDeviceService,
        IAuditLogService? auditLogService,
        IMemberAdminService? memberAdminService,
        IPrivacyNoticeService? privacyNoticeService,
        IDataSubjectService? dataSubjectService,
        IOrganizationUnitService? organizationUnitService,
        IOrganizationSettingsService? organizationSettingsService)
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

        if (identityService is not null && realtimePublisher is not null)
        {
            // Size the resume gate from the node. Only the untouched fallback gate is replaced, so a gate a test installed stays.
            ResumeAdmissionGate current = IdentityHandlers.ResumeGate;
            if (current.Capacity == ResumeAdmissionGate.DefaultMaxConcurrent && current.QueueWait == ResumeAdmissionGate.DefaultQueueWait)
            {
                int poolMax = ResumeAdmissionSizing.ResolvePoolMax(options.PostgresConnectionString);
                int cpuCount = Environment.ProcessorCount;
                int slots = ResumeAdmissionSizing.Compute(options.MaxConnections, poolMax, cpuCount, options.ResumeMaxConcurrent);
                IdentityHandlers.ResumeGate = new ResumeAdmissionGate(slots, ResumeAdmissionGate.DefaultQueueWait, TimeProvider.System, logger);
                logger.ResumeGateSized(slots, (int)ResumeAdmissionGate.DefaultQueueWait.TotalMilliseconds, options.ResumeMaxConcurrent.HasValue ? "override" : "derived", poolMax, options.MaxConnections, cpuCount);
            }

            _ = builder.MapHandlers(() => new IdentityHandlers(identityService, registry, realtimePublisher, chatServices?.RoomBinder));
        }

        if (pushDeviceService is not null)
        {
            _ = builder.MapHandlers(() => new PushDeviceHandlers(pushDeviceService, registry));
        }

        if (rbacService is not null)
        {
            _ = builder.MapHandlers(() => new OrganizationRbacHandlers(rbacService, registry));
        }

        if (auditLogService is not null)
        {
            _ = builder.MapHandlers(() => new AuditLogHandlers(auditLogService, registry));
        }

        if (privacyNoticeService is not null)
        {
            _ = builder.MapHandlers(() => new PrivacyNoticeHandlers(privacyNoticeService, registry));
        }

        if (dataSubjectService is not null)
        {
            _ = builder.MapHandlers(() => new DataSubjectHandlers(dataSubjectService, registry));
        }

        if (organizationUnitService is not null)
        {
            _ = builder.MapHandlers(() => new OrganizationUnitHandlers(organizationUnitService, registry));
        }

        if (organizationSettingsService is not null)
        {
            _ = builder.MapHandlers(() => new OrganizationSettingsHandlers(organizationSettingsService, registry));
        }

        if (memberAdminService is not null)
        {
            _ = builder.MapHandlers(() => new MemberAdminHandlers(memberAdminService, registry));
        }

        if (chatServices is not null)
        {
            _ = builder.MapHandlers(() => new ChatHandlers(chatServices.Messaging, chatServices.Sync, registry));
            _ = builder.MapHandlers(() => new ChatRoomHandlers(chatServices.RoomCreation, chatServices.RoomMembership, registry));
            _ = builder.MapHandlers(() => new ChatLabelHandlers(chatServices.Labels, registry));
            _ = builder.MapHandlers(() => new ChatContactHandlers(chatServices.Contacts, registry));
            _ = builder.MapHandlers(() => new ChatManagementHandlers(chatServices.Moderation, chatServices.Preferences, chatServices.Board, registry));
            _ = builder.MapHandlers(() => new ChatMessageActionHandlers(chatServices.MessageActions, registry));
            _ = builder.MapHandlers(() => new ChatOverseeHandlers(chatServices.Oversee, registry));
            _ = builder.MapHandlers(() => new ChatPresenceHandlers(chatServices.Presence, registry));
            _ = builder.MapHandlers(() => new ChatReactionHandlers(chatServices.Reactions, registry));
        }

        if (storageService is not null)
        {
            _ = builder.MapHandlers(() => new StorageHandlers(storageService, registry));
        }

        if (omnichannelService is not null)
        {
            _ = builder.MapHandlers(() => new OmnichannelHandlers(omnichannelService, registry));
            _ = builder.MapHandlers(() => new OmnichannelMessageActionHandlers(omnichannelService, registry));
        }

        if (omniRoutingService is not null)
        {
            _ = builder.MapHandlers(() => new OmnichannelRoutingHandlers(omniRoutingService, registry));
        }

        if (omniTagService is not null)
        {
            _ = builder.MapHandlers(() => new OmnichannelTagHandlers(omniTagService, registry));
        }

        if (omniQuickReplyService is not null)
        {
            _ = builder.MapHandlers(() => new OmnichannelQuickReplyHandlers(omniQuickReplyService, registry));
        }

        if (omniInboxService is not null)
        {
            _ = builder.MapHandlers(() => new OmnichannelInboxHandlers(omniInboxService, registry));
        }

        configureExtraHandlers?.Invoke(builder);

        _ = builder.ConfigureDispatchOptions(o =>
        {
            // The limiters are per host: a process-wide per-address bucket would leak lockout state between hosts in one process.
            // The bucket is registered first because PolicyRateLimiter resolves TokenBucketLimiter from InstanceManager in its constructor.
            TokenBucketLimiter bucket = new();
            InstanceManager.Instance.Register(bucket);
            PolicyRateLimiter policy = new();
            InstanceManager.Instance.Register(policy);
            _ = o.WithMiddleware(new PermissionMiddleware())
                 .WithMiddleware(new ProtocolGateMiddleware(registry, logger))
                 .WithMiddleware(new RateLimitMiddleware(policy, bucket))
                 .WithMiddleware(new TimeoutMiddleware())
                 .WithMiddleware(new OrganizationScopeMiddleware(registry, logger, rbacService))
                 .WithMiddleware(new HandlerFaultMiddleware(logger))
                 .WithErrorHandling((ex, opcode) =>
                     logger.DispatchFault(ex, Guid.CreateVersion7(), opcode));
        });

        _ = builder.MapWebSocket<DefaultProtocol>()
            .OnPort(options.WebSocketPort)
            .WithPath(normalizedPath)
            .Bind();

#pragma warning disable NALIX040 // Default BufferPoolManager is used until custom pool tuning is needed.
#pragma warning disable NALIX041 // ConnectionHub is passed via UseConnectionHub(connectionHub) above.
#pragma warning disable NALIX044 // Nx uses WebSocket-only transport; TCP listener is intentionally omitted.
        return builder.Build();
#pragma warning restore NALIX044
#pragma warning restore NALIX041
#pragma warning restore NALIX040
    }

    internal static string GetServerPublicKeyHex()
        => Convert.ToHexStringLower(HandshakeHandlers.ServerPublicKey.AsSpan());
}
