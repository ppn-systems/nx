// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Security;
using Nalix.Framework.Injection;
using Nalix.Framework.Injection.DI;
using Nalix.Network.RateLimiting;
using Nalix.Environment.Configuration;
using Nalix.Runtime.Options;
using Nx.Host.Configuration;
using Xunit;

namespace Nx.Host.Tests;

[Collection("NxHostWebSocket")]
public sealed class ConnectionQuotaWebSocketIntegrationTests
{
    private const string Office = "203.0.113.7";
    private const string Other = "203.0.113.8";

    [Fact]
    public async Task ForwardedAddress_DefaultThrottling_AdmitsTwentyConnections()
    {
        await this.RunAsync(new ThrottlingOptions(), async connect =>
        {
            for (int i = 0; i < 20; i++)
            {
                _ = await connect(Office).ConfigureAwait(false);
            }
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ForwardedAddress_QuotaOfThree_RefusesTheFourthAndStillAdmitsAnotherAddress()
    {
        await this.RunAsync(ThrottlingOptions.Parse("3", "100", null, null, null), async connect =>
        {
            for (int i = 0; i < 3; i++)
            {
                _ = await connect(Office).ConfigureAwait(false);
            }

            _ = await Assert.ThrowsAsync<WebSocketException>(() => connect(Office)).ConfigureAwait(false);
            _ = await connect(Other).ConfigureAwait(false);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task Apply_SetsGlobalBucketThroughStandardTokenBucketOptions()
    {
        await this.RunAsync(ThrottlingOptions.Parse(null, null, "321", "45", null), _ =>
        {
            TokenBucketOptions bucket = ConfigurationManager.Instance.Get<TokenBucketOptions>();
            Assert.Equal(RateLimitPartition.Connection, bucket.Partition);
            Assert.Equal(100, bucket.EndpointAggregateMultiplier);
            Assert.Equal(100_000, bucket.MaxTrackedEndpoints);
            Assert.Equal(321, bucket.CapacityTokens);
            Assert.Equal(45.0, bucket.RefillTokensPerSecond);
            Assert.Equal(30, bucket.HardLockoutSeconds);
            Assert.Equal(5, bucket.MaxSoftViolations);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task Apply_SetsConnectionPartitionAndAggregateThroughStandardTokenBucketOptions()
    {
        await this.RunAsync(ThrottlingOptions.Parse(null, null, "321", "45", "7"), _ =>
        {
            TokenBucketOptions bucket = ConfigurationManager.Instance.Get<TokenBucketOptions>();
            Assert.Equal(RateLimitPartition.Connection, bucket.Partition);
            Assert.Equal(7, bucket.EndpointAggregateMultiplier);
            Assert.Equal(321, bucket.CapacityTokens);
            Assert.Equal(45.0, bucket.RefillTokensPerSecond);
            Assert.Equal(30, bucket.HardLockoutSeconds);
            Assert.Equal(5, bucket.MaxSoftViolations);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    private async Task RunAsync(ThrottlingOptions throttling, Func<Func<string, Task<ClientWebSocket>>, Task> body)
    {
        string dir = Path.Combine(Path.GetTempPath(), "nx-conn-quota-ws-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(dir);
        ushort port = AllocateFreeTcpPort();
        ClientAddressOptions clientAddress = ClientAddressOptions.Parse("127.0.0.0/8", null);
        HostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(dir, "host.cert"),
            MaxConnections = 64,
            ClientAddress = clientAddress,
            Throttling = throttling,
        };

        // The connection guard is a process-wide Nalix singleton built once with the quota options; drop any guard left by an earlier host.
        RemoveGuard();
        HostRuntime runtime = Startup.BuildHost(options, NullLogger.Instance);
        List<ClientWebSocket> sockets = [];
        try
        {
            await runtime.Application.ActivateAsync(CancellationToken.None).ConfigureAwait(false);
            await WaitForGuardToTrustAsync(clientAddress).ConfigureAwait(false);

            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            async Task<ClientWebSocket> Connect(string forwarded)
            {
                ClientWebSocket socket = new();
                socket.Options.SetRequestHeader("CF-Connecting-IP", forwarded);
                try
                {
                    await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws/"), timeout.Token).ConfigureAwait(false);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }

                sockets.Add(socket);
                return socket;
            }

            await body(Connect).ConfigureAwait(false);
        }
        finally
        {
            foreach (ClientWebSocket socket in sockets)
            {
                socket.Dispose();
            }

            await runtime.Application.DeactivateAsync(CancellationToken.None).ConfigureAwait(false);
            await runtime.DisposeAsync().ConfigureAwait(false);
            RemoveGuard();
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
                // Ignore temp cleanup races.
            }
        }
    }

    private static void RemoveGuard()
    {
        _ = SingletonBase<InstanceManager>.Instance.RemoveInstance(typeof(IConnectionGuard));
        _ = SingletonBase<InstanceManager>.Instance.RemoveInstance(typeof(ConnectionGuard));
        _ = SingletonBase<InstanceManager>.Instance.RemoveInstance(typeof(IProofOfWorkPolicy));
    }

    // The guard reloads the trusted-proxy file through a file watcher; wait until it trusts loopback. The token is a hang guard only.
    private static async Task WaitForGuardToTrustAsync(ClientAddressOptions clientAddress)
    {
        IConnectionGuard guard = SingletonBase<InstanceManager>.Instance.GetExistingInstance<IConnectionGuard>()
            ?? throw new InvalidOperationException("IConnectionGuard is not registered.");
        bool expected = false;
        foreach (IPNetwork network in clientAddress.TrustedProxies)
        {
            expected |= network.Contains(IPAddress.Loopback);
        }

        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        IPEndPoint loopback = new(IPAddress.Loopback, 0);
        while (guard.IsTrustedProxy(loopback) != expected)
        {
            timeout.Token.ThrowIfCancellationRequested();
            await Task.Yield();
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
