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
using Nx.Abstractions.Omnichannel.Routing;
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
    /// <summary>Builds the host around the services that <paramref name="composeServices"/> makes once the hub exists.</summary>
    /// <param name="options">The host options.</param>
    /// <param name="logger">The host logger.</param>
    /// <param name="composeServices">Builds the services; a member left null is not composed and its packets are not mapped.</param>
    /// <param name="configureExtraHandlers">Maps further handlers.</param>
    /// <param name="audienceResolver">Who hears of a conversation, needed before any service exists; managers only when null.</param>
    /// <returns>The built host.</returns>
    internal static HostRuntime BuildHost(
        HostOptions options,
        ILogger logger,
        Func<HostRealtime, HostServices> composeServices,
        Action<INetworkApplicationBuilder>? configureExtraHandlers = null,
        IAudienceResolver? audienceResolver = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(composeServices);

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
        RealtimeCollaborators collaborators = RealtimeCollaborators.Create(connectionHub, connectionHub, groupStore, registry, audienceResolver, logger);
        RealtimePublisher realtimePublisher = new(collaborators);

        OmnichannelNotifiers notifiers = new(
            collaborators.Conversations,
            collaborators.Contacts,
            collaborators.FollowUps,
            collaborators.Catalogs,
            collaborators.Routing,
            collaborators.ChannelAccounts,
            collaborators.Deals);

        HostServices services = composeServices(new HostRealtime(
            registry,
            realtimePublisher,
            notifiers,
            collaborators.Presence,
            collaborators.Organization,
            collaborators.Announcements));
        onConnectionRemoved = services.Identity?.OnConnectionRemoved;

        NetworkApplication app = BuildCore(options, logger, connectionHub, registry, services, realtimePublisher, configureExtraHandlers);

        return new HostRuntime
        {
            Application = app,
            ConnectionHub = connectionHub,
            GroupObserver = groupObserver,
            ConnectionRegistry = registry,
            RealtimePublisher = realtimePublisher,
            Services = services,
            Notifiers = notifiers,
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
