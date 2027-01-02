// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Nalix.Hosting;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Socket.Connection;

namespace Nx.Host.Tests.Fixtures;

/// <summary>
/// Ports for the hosts and relays of these tests. A free port can be taken by another process before it is bound, so
/// whoever can not bind the one it got takes a new one.
/// </summary>
internal static class TestHost
{
    private const int Attempts = 10;

    /// <summary>
    /// Builds a host. Every test builds its host here, so that a change of <see cref="Startup.BuildHost"/> touches this
    /// file only.
    /// </summary>
    public static HostRuntime Build(
        HostOptions options,
        ILogger logger,
        Func<HostRealtime, HostServices>? services = null,
        Action<INetworkApplicationBuilder>? handlers = null,
        IAudienceResolver? audience = null)
        => Startup.BuildHost(options, logger, services ?? (static _ => new HostServices()), handlers, audience);

    /// <summary>Builds a host for a free port with <paramref name="build"/> and starts it.</summary>
    public static async Task<(HostRuntime Runtime, Uri WebSocket)> StartAsync(Func<ushort, HostRuntime> build)
    {
        for (int attempt = 1; ; attempt++)
        {
            ushort port = FreePort();
            HostRuntime runtime = build(port);
            bool started = false;
            try
            {
                await runtime.Application.ActivateAsync(CancellationToken.None).ConfigureAwait(false);
                started = true;
                return (runtime, UriOf(port));
            }
            catch (SocketException ex) when (IsTaken(ex) && attempt < Attempts)
            {
                // The next round takes another port.
            }
            finally
            {
                if (!started)
                {
                    await runtime.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    /// Runs the PostgreSQL-backed host on a free port and returns once it answers. The host stops when the returned
    /// source is cancelled, at the latest after <paramref name="life"/>.
    /// </summary>
    public static async Task<(Task Host, Uri WebSocket, CancellationTokenSource Stop)> RunAsync(Func<ushort, HostOptions> options, TimeSpan life)
    {
        for (int attempt = 1; ; attempt++)
        {
            ushort port = FreePort();
            HostOptions chosen = options(port);

            // PostgresHost.RunAsync connects to the database before it builds the host, and nobody may read the server key
            // until a host has set up Nalix's object pool: read earlier, it fails for the rest of the process. A host
            // built and dropped sets the pool up.
            await using (Build(chosen, NullLogger.Instance).ConfigureAwait(false))
            {
            }

            // Ours until it is handed out: nobody else can stop a host that the caller does not get.
            CancellationTokenSource? owned = new(life);
            Task host = Task.CompletedTask;
            try
            {
                host = PostgresHost.RunAsync(chosen, NullLoggerFactory.Instance, NullLogger.Instance, owned);
                await AnswersAsync(UriOf(port), host).ConfigureAwait(false);
                CancellationTokenSource stop = owned;
                owned = null;
                return (host, UriOf(port), stop);
            }
            catch (SocketException ex) when (IsTaken(ex) && attempt < Attempts)
            {
                // The next round takes another port.
            }
            finally
            {
                if (owned is not null)
                {
                    await owned.CancelAsync().ConfigureAwait(false);
                    await host.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                }

                owned?.Dispose();
            }
        }
    }

    /// <summary>Starts an HTTP listener below <c>/ws/</c> on a free port, for a relay or a stand-in.</summary>
    public static HttpListener Listen(out ushort port)
    {
        for (int attempt = 1; ; attempt++)
        {
            port = FreePort();
            HttpListener listener = new();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            try
            {
                listener.Start();
                return listener;
            }
            catch (HttpListenerException) when (attempt < Attempts)
            {
                listener.Close();
            }
        }
    }

    private static ushort FreePort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static Uri UriOf(ushort port) => new($"ws://127.0.0.1:{port}/ws/");

    private static bool IsTaken(SocketException exception) => exception.SocketErrorCode == SocketError.AddressAlreadyInUse;

    // The server key is this process's, so another process on the port does not pass the handshake. Another host of this
    // process would, and the classes that start hosts run one at a time.
    private static async Task AnswersAsync(Uri uri, Task host)
    {
        long started = Stopwatch.GetTimestamp();
        while (true)
        {
            if (host.IsCompleted)
            {
                await host.ConfigureAwait(false);
                throw new InvalidOperationException("The host stopped before it answered.");
            }

            SocketSession session = new(new SocketSessionOptions { WebSocketUri = uri, ServerPublicKeyHex = Startup.GetServerPublicKeyHex() });
            await using (session.ConfigureAwait(false))
            {
                try
                {
                    if ((await session.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk)
                    {
                        return;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException && Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(30))
                {
                    // Not listening yet.
                }
            }

            if (Stopwatch.GetElapsedTime(started) > TimeSpan.FromSeconds(30))
            {
                throw new TimeoutException($"The host did not answer on {uri} within 30 s.");
            }

            await Task.Delay(50).ConfigureAwait(false);
        }
    }
}
