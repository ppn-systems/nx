// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nalix.Abstractions.Networking;
using Nalix.Framework.Injection;
using Nalix.Framework.Injection.DI;
using Nx.Contracts.Common;
using Nx.Handlers.Throttling;
using Nx.Host.Configuration;
using Nx.Socket.Session;
using Xunit;

namespace Nx.Host.Tests;

[Collection("NxHostWebSocket")]
public sealed class HostThrottlingIsolationWebSocketIntegrationTests
{
    [Fact]
    public async Task NextHost_AfterPreviousHostLockedOutLoopback_StillCompletesHandshake()
    {
        await this.LockOutLoopbackOnHostAsync().ConfigureAwait(true);

        string dir = Path.Combine(Path.GetTempPath(), "nx-throttle-iso-b-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(dir);
        ushort port = AllocateFreeTcpPort();
        HostRuntime runtime = Startup.BuildHost(CreateOptions(dir, port), NullLogger.Instance);
        try
        {
            await runtime.Application.ActivateAsync(CancellationToken.None).ConfigureAwait(true);

            SocketSession session = new(new SocketSessionOptions
            {
                WebSocketUri = new Uri($"ws://127.0.0.1:{port}/ws/"),
                ServerPublicKeyHex = Startup.GetServerPublicKeyHex(),
                Platform = ClientPlatform.Windows,
                Build = "test-throttle-isolation",
            });

            // Below the 15 s server handshake deadline so a regression fails fast; hang guard only.
            using CancellationTokenSource guard = new(TimeSpan.FromSeconds(10));
            try
            {
                WireHelloOutcome result = await session.ConnectAndNegotiateAsync(guard.Token).ConfigureAwait(true);
                Assert.True(result.IsOk, "Handshake on the second host must not inherit the first host's loopback lockout.");
            }
            finally
            {
                await session.DisposeAsync().ConfigureAwait(true);
            }
        }
        finally
        {
            await runtime.Application.DeactivateAsync(CancellationToken.None).ConfigureAwait(true);
            await runtime.DisposeAsync().ConfigureAwait(true);
            TryDelete(dir);
        }
    }

    private async Task LockOutLoopbackOnHostAsync()
    {
        string dir = Path.Combine(Path.GetTempPath(), "nx-throttle-iso-a-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(dir);
        ushort port = AllocateFreeTcpPort();
        HostRuntime runtime = Startup.BuildHost(CreateOptions(dir, port), NullLogger.Instance);
        try
        {
            await runtime.Application.ActivateAsync(CancellationToken.None).ConfigureAwait(false);

            using ClientWebSocket socket = new();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws/"), timeout.Token).ConfigureAwait(false);

            // The hub registers the connection asynchronously after the upgrade; yield (no sleeps). The token is a hang guard only.
            while (runtime.ConnectionHub.ListConnections().Count == 0)
            {
                timeout.Token.ThrowIfCancellationRequested();
                await Task.Yield();
            }

            INetworkEndpoint? endpoint = null;
            foreach (IConnection connection in runtime.ConnectionHub.ListConnections())
            {
                endpoint = connection.NetworkEndpoint;
            }

            Assert.NotNull(endpoint);

            ScopedRateLimiter limiter = SingletonBase<InstanceManager>.Instance.GetExistingInstance<ScopedRateLimiter>()
                ?? throw new InvalidOperationException("ScopedRateLimiter is not registered.");

            // A fresh connection id per call so only the per-address tier drains.
            const int MaxIterations = 10_000;
            bool lockedOut = false;
            for (int i = 0; i < MaxIterations && !lockedOut; i++)
            {
                RateLimitVerdict verdict = limiter.EvaluateUnattributed(ulong.MaxValue - (ulong)i, endpoint);
                lockedOut = !verdict.Allowed && verdict.DeniedBy == RateLimitScope.Address;
            }

            Assert.True(lockedOut, "Address-tier throttle was not reached within the iteration bound.");

            await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token).ConfigureAwait(false);
        }
        finally
        {
            await runtime.Application.DeactivateAsync(CancellationToken.None).ConfigureAwait(false);
            await runtime.DisposeAsync().ConfigureAwait(false);
            TryDelete(dir);
        }
    }

    private static HostOptions CreateOptions(string dir, ushort port)
        => new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(dir, "host.cert"),
            MaxConnections = 128,
        };

    private static void TryDelete(string dir)
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
            // Ignore temp cleanup races.
        }
    }

    private static ushort AllocateFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        ushort port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
