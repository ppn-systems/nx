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
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Application.Identity;
using Nx.Handlers.Chat;
using Nx.Handlers.Identity;
using Nx.Handlers.Middleware;
using Nx.Handlers.Protocol;
using Nx.Handlers.Realtime;
using Nx.Handlers.Session;
using Nx.Host.Configuration;

namespace Nx.Host;

/// <summary>
/// Configures Nalix hosting, WebSocket transport, middleware pipeline, and packet handlers for <c>Nx.Host</c>.
/// </summary>
internal static partial class Startup
{
    internal static NxHostRuntime BuildHost(
        NxHostOptions options,
        ILogger logger,
        Func<IRealtimePublisher, (IIdentitySessionService Service, Action<ulong>? OnConnectionRemoved)>? identityFactory = null,
        Action<INetworkApplicationBuilder>? configureExtraHandlers = null,
        Func<IRealtimePublisher, IChatRoomService>? chatFactory = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        ConnectionHub connectionHub = new();
        InMemoryGroupStore groupStore = new();
        GroupMembershipObserver groupObserver = new(connectionHub, groupStore);

        Action<ulong>? onConnectionRemoved = null;
        NxConnectionRegistry registry = new(connectionHub, id => onConnectionRemoved?.Invoke(id));
        NxRealtimePublisher realtimePublisher = new(connectionHub, connectionHub, groupStore, registry);

        IIdentitySessionService? identityService = null;
        if (identityFactory is not null)
        {
            (identityService, onConnectionRemoved) = identityFactory(realtimePublisher);
        }

        IChatRoomService? chatService = chatFactory is not null ? chatFactory(realtimePublisher) : null;

        NetworkApplication app = BuildCore(
            options,
            logger,
            connectionHub,
            registry,
            identityService,
            chatService,
            realtimePublisher,
            configureExtraHandlers);

        return new NxHostRuntime
        {
            Application = app,
            ConnectionHub = connectionHub,
            GroupObserver = groupObserver,
            ConnectionRegistry = registry,
            RealtimePublisher = realtimePublisher,
        };
    }

    private static NetworkApplication BuildCore(
        NxHostOptions options,
        ILogger logger,
        ConnectionHub connectionHub,
        NxConnectionRegistry registry,
        IIdentitySessionService? identityService,
        IChatRoomService? chatService,
        NxRealtimePublisher? realtimePublisher,
        Action<INetworkApplicationBuilder>? configureExtraHandlers)
    {
        string normalizedPath = NxHostOptions.NormalizeWebSocketPath(options.WebSocketPath);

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
            })
            .Configure<ConnectionGuardOptions>(o => o.MaxConnections = options.MaxConnections)
            .MapHandlers(() => new WireHelloHandlers(registry));

        if (identityService is not null && realtimePublisher is not null)
        {
            _ = builder.MapHandlers(() => new IdentityHandlers(identityService, registry, realtimePublisher, chatService));
        }

        if (chatService is not null)
        {
            _ = builder.MapHandlers(() => new ChatHandlers(chatService, registry));
        }

        configureExtraHandlers?.Invoke(builder);

        _ = builder.ConfigureDispatchOptions(o =>
        {
            _ = o.WithMiddleware(new PermissionMiddleware())
                 .WithMiddleware(new ProtocolGateMiddleware(registry, logger))
                 .WithMiddleware(new RateLimitMiddleware())
                 .WithMiddleware(new TimeoutMiddleware())
                 .WithMiddleware(new OrganizationScopeMiddleware(registry, logger))
                 .WithMiddleware(new HandlerFaultMiddleware(logger))
                 .WithErrorHandling((ex, opcode) =>
                     LogDispatchFault(logger, ex, Guid.CreateVersion7(), opcode));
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

    [LoggerMessage(
        EventId = 1005,
        Level = LogLevel.Error,
        Message = "Unhandled dispatch fault CorrelationId={CorrelationId}, OpCode=0x{OpCode:X4}.")]
    private static partial void LogDispatchFault(ILogger logger, Exception exception, Guid correlationId, ushort opCode);
}
