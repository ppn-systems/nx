// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;
using Nalix.Hosting;
using Nalix.Hosting.Protocols;
using Nalix.Network.Connections;
using Nalix.Network.Options;
using Nalix.Runtime.Groups;
using Nalix.Runtime.Handlers;
using Nalix.Runtime.Middleware.Standard;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Storage;
using Nx.Handlers.Chat;
using Nx.Handlers.Identity;
using Nx.Handlers.Middleware;
using Nx.Handlers.Omnichannel;
using Nx.Handlers.Protocol;
using Nx.Handlers.Realtime;
using Nx.Handlers.Session;
using Nx.Handlers.Storage;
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
        Func<IRealtimePublisher, IChatRoomService>? chatFactory = null,
        IStorageService? storageService = null,
        Func<IOmnichannelRealtimeNotifier, IOmnichannelService>? omnichannelFactory = null,
        Func<IOmnichannelRealtimeNotifier, IOmniPresence, IOmniRoutingService>? omniRoutingFactory = null,
        IOmniAudienceResolver? omniAudienceResolver = null,
        Func<IOmnichannelRealtimeNotifier, IOmniTagService>? omniTagFactory = null,
        Func<IOmnichannelRealtimeNotifier, IOmniQuickReplyService>? omniQuickReplyFactory = null,
        IPushDeviceService? pushDeviceService = null,
        IAuditLogService? auditLogService = null,
        Func<IRealtimePublisher, IMemberAdminService>? memberAdminFactory = null,
        Func<IOmnichannelRealtimeNotifier, IOmniInboxService>? omniInboxFactory = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        if (options.WebSocketAllowedOrigins.Count == 0
            && (string.Equals(options.EnvironmentName, "Production", StringComparison.OrdinalIgnoreCase)
                || string.Equals(options.EnvironmentName, "Staging", StringComparison.OrdinalIgnoreCase)))
        {
            logger.AllowedOriginsNotConfigured(HostOptions.AllowedOriginsVariable);
        }

        ConnectionHub connectionHub = new();
        InMemoryGroupStore groupStore = new();
        GroupMembershipObserver groupObserver = new(connectionHub, groupStore);

        Action<ulong>? onConnectionRemoved = null;
        ConnectionRegistry registry = new(connectionHub, id => onConnectionRemoved?.Invoke(id));
        RealtimePublisher realtimePublisher = new(connectionHub, connectionHub, groupStore, registry, omniAudienceResolver);

        IIdentitySessionService? identityService = null;
        IOrganizationRbacService? rbacService = null;
        if (identityFactory is not null)
        {
            (identityService, rbacService, onConnectionRemoved) = identityFactory(realtimePublisher);
        }

        IChatRoomService? chatService = chatFactory is not null ? chatFactory(realtimePublisher) : null;
        IOmnichannelService? omnichannelService = omnichannelFactory is not null ? omnichannelFactory(realtimePublisher) : null;
        IMemberAdminService? memberAdminService = memberAdminFactory is not null ? memberAdminFactory(realtimePublisher) : null;
        IOmniRoutingService? omniRoutingService = omniRoutingFactory is not null
            ? omniRoutingFactory(realtimePublisher, new ConnectionRegistryOmniPresence(registry))
            : null;
        IOmniTagService? omniTagService = omniTagFactory is not null ? omniTagFactory(realtimePublisher) : null;
        IOmniQuickReplyService? omniQuickReplyService = omniQuickReplyFactory is not null ? omniQuickReplyFactory(realtimePublisher) : null;
        IOmniInboxService? omniInboxService = omniInboxFactory is not null ? omniInboxFactory(realtimePublisher) : null;

        NetworkApplication app = BuildCore(
            options,
            logger,
            connectionHub,
            registry,
            identityService,
            rbacService,
            chatService,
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
            memberAdminService);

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
        IChatRoomService? chatService,
        IStorageService? storageService,
        IOmnichannelService? omnichannelService,
        IOmniRoutingService? omniRoutingService,
        IOmniTagService? omniTagService,
        IOmniQuickReplyService? omniQuickReplyService,
        IOmniInboxService? omniInboxService,
        RealtimePublisher? realtimePublisher,
        Action<INetworkApplicationBuilder>? configureExtraHandlers,
        IPushDeviceService? pushDeviceService,
        IAuditLogService? auditLogService,
        IMemberAdminService? memberAdminService)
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
            })
            .Configure<ConnectionGuardOptions>(o => o.MaxConnections = options.MaxConnections)
            .MapHandlers(() => new WireHelloHandlers(registry));

        if (identityService is not null && realtimePublisher is not null)
        {
            _ = builder.MapHandlers(() => new IdentityHandlers(identityService, registry, realtimePublisher, chatService));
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

        if (memberAdminService is not null)
        {
            _ = builder.MapHandlers(() => new MemberAdminHandlers(memberAdminService, registry));
        }

        if (chatService is not null)
        {
            _ = builder.MapHandlers(() => new ChatHandlers(chatService, registry));
        }

        if (storageService is not null)
        {
            _ = builder.MapHandlers(() => new StorageHandlers(storageService, registry));
        }

        if (omnichannelService is not null)
        {
            _ = builder.MapHandlers(() => new OmnichannelHandlers(omnichannelService, registry));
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
            _ = o.WithMiddleware(new PermissionMiddleware())
                 .WithMiddleware(new ProtocolGateMiddleware(registry, logger))
                 .WithMiddleware(new RateLimitMiddleware())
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

/// <summary>
/// AOT-safe <see cref="LoggerMessage.Define(LogLevel, EventId, string)"/> delegate for WebSocket origin configuration.
/// </summary>
internal static class OriginLogging
{
    private static readonly Action<ILogger, string, Exception?> s_allowedOriginsNotConfigured = LoggerMessage.Define<string>(
        LogLevel.Warning,
        new EventId(3, nameof(AllowedOriginsNotConfigured)),
        "Browser clients from any origin are accepted until {VariableName} is set.");

    public static void AllowedOriginsNotConfigured(this ILogger logger, string variableName)
        => s_allowedOriginsNotConfigured(logger, variableName, null);
}
