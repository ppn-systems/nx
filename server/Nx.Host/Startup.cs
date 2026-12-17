using System;
using Microsoft.Extensions.Logging;
using Nalix.Hosting;
using Nalix.Hosting.Protocols;
using Nalix.Network.Options;
using Nalix.Runtime.Handlers;
using Nalix.Runtime.Middleware.Standard;
using Nx.Handlers.Middleware;
using Nx.Handlers.Protocol;
using Nx.Host.Configuration;

namespace Nx.Host;

/// <summary>
/// Configures Nalix hosting, WebSocket transport, middleware pipeline, and packet handlers for <c>Nx.Host</c>.
/// </summary>
internal static class Startup
{
    internal static NetworkApplication Build(
        NxHostOptions options,
        ILogger logger,
        Action<INetworkApplicationBuilder>? configureExtraHandlers = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        string normalizedPath = NxHostOptions.NormalizeWebSocketPath(options.WebSocketPath);

        INetworkApplicationBuilder builder = NetworkApplication.CreateBuilder()
            .UseLogger(logger)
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
            .MapHandlers(static () => new WireHelloHandlers());

        configureExtraHandlers?.Invoke(builder);

        _ = builder.ConfigureDispatchOptions(o =>
        {
            _ = o.WithMiddleware(new PermissionMiddleware())
                 .WithMiddleware(new ProtocolGateMiddleware(logger))
                 .WithMiddleware(new RateLimitMiddleware())
                 .WithMiddleware(new TimeoutMiddleware())
                 .WithErrorHandling((ex, opcode) =>
                     logger.LogError(ex, "Dispatch error on opcode 0x{Opcode:X4}", opcode));
        });

        _ = builder.MapWebSocket<DefaultProtocol>()
            .OnPort(options.WebSocketPort)
            .WithPath(normalizedPath)
            .Bind();

#pragma warning disable NALIX040 // Default BufferPoolManager is used until custom pool tuning is needed.
#pragma warning disable NALIX041 // Default ConnectionHub is created by NetworkApplicationBuilder.
#pragma warning disable NALIX044 // Nx uses WebSocket-only transport; TCP listener is intentionally omitted.
        return builder.Build();
#pragma warning restore NALIX044
#pragma warning restore NALIX041
#pragma warning restore NALIX040
    }

    internal static string GetServerPublicKeyHex()
        => Convert.ToHexStringLower(HandshakeHandlers.ServerPublicKey.AsSpan());
}
