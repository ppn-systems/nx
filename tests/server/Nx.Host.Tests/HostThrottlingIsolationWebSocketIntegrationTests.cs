// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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
using Nalix.Runtime.Throttling;
using Nx.Contracts.Common;
using Nx.Host.Configuration;
using Nx.Socket.Connection;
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

            TokenBucketLimiter limiter = SingletonBase<InstanceManager>.Instance.GetExistingInstance<TokenBucketLimiter>()
                ?? throw new InvalidOperationException("TokenBucketLimiter is not registered.");

            const int MaxIterations = 10_000;
            bool lockedOut = false;
            for (int i = 0; i < MaxIterations && !lockedOut; i++)
            {
                lockedOut = limiter.Evaluate(endpoint).Reason == TokenBucketLimiter.RateLimitReason.HardLockout;
            }

            Assert.True(lockedOut, "Loopback lockout was not reached within the iteration bound.");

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
