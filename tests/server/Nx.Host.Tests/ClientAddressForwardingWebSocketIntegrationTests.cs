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
using Nalix.Abstractions.Security;
using Nalix.Framework.Injection;
using Nalix.Framework.Injection.DI;
using Nalix.Network.RateLimiting;
using Nx.Host.Configuration;
using Xunit;

namespace Nx.Host.Tests;

[Collection("NxHostWebSocket")]
public sealed class ClientAddressForwardingWebSocketIntegrationTests
{
    private const string Forwarded = "203.0.113.7";

    [Fact]
    public async Task TrustedPeer_CfConnectingIp_BecomesTheConnectionAddress()
    {
        string? address = await this.ConnectAsync(ClientAddressOptions.Parse("127.0.0.0/8", null), Forwarded).ConfigureAwait(true);
        Assert.Equal(Forwarded, address);
    }

    [Fact]
    public async Task UntrustedPeer_CfConnectingIp_IsRejectedAtUpgrade()
    {
        _ = await Assert.ThrowsAsync<WebSocketException>(
            () => this.ConnectAsync(ClientAddressOptions.Parse("10.0.0.0/8", null), Forwarded)).ConfigureAwait(true);
    }

    [Fact]
    public async Task NoHeader_KeepsThePhysicalAddress()
    {
        string? address = await this.ConnectAsync(ClientAddressOptions.Parse("127.0.0.0/8", null), null).ConfigureAwait(true);
        Assert.Equal("127.0.0.1", address);
    }

    [Fact]
    public async Task Disabled_IgnoresTheHeader()
    {
        string? address = await this.ConnectAsync(new ClientAddressOptions(), Forwarded).ConfigureAwait(true);
        Assert.Equal("127.0.0.1", address);
    }

    [Fact]
    public async Task ClientAddressHost_Disposed_LeavesNoConnectionGuardRegistered()
    {
        _ = await this.ConnectAsync(new ClientAddressOptions(), null).ConfigureAwait(true);
        Assert.Null(SingletonBase<InstanceManager>.Instance.GetExistingInstance<IConnectionGuard>());
    }

    private async Task<string?> ConnectAsync(ClientAddressOptions clientAddress, string? forwardedFor)
    {
        string dir = Path.Combine(Path.GetTempPath(), "nx-client-ip-ws-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(dir);
        ushort port = AllocateFreeTcpPort();
        HostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(dir, "host.cert"),
            MaxConnections = 16,
            ClientAddress = clientAddress,
        };

        // Nalix keeps one process-wide connection guard that reads the trusted-proxy file only when it is created; drop any guard left by an earlier host.
        _ = SingletonBase<InstanceManager>.Instance.RemoveInstance(typeof(IConnectionGuard));
        _ = SingletonBase<InstanceManager>.Instance.RemoveInstance(typeof(ConnectionGuard));
        HostRuntime runtime = Startup.BuildHost(options, NullLogger.Instance);
        try
        {
            await runtime.Application.ActivateAsync(CancellationToken.None).ConfigureAwait(false);
            await WaitForGuardToTrustAsync(clientAddress).ConfigureAwait(false);

            using ClientWebSocket socket = new();
            if (forwardedFor is not null)
            {
                socket.Options.SetRequestHeader("CF-Connecting-IP", forwardedFor);
            }

            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws/"), timeout.Token).ConfigureAwait(false);

            // The hub registers the connection asynchronously after the upgrade; yield (no sleeps) until it is visible. The token is a hang guard only.
            while (runtime.ConnectionHub.ListConnections().Count == 0)
            {
                timeout.Token.ThrowIfCancellationRequested();
                await Task.Yield();
            }

            string? address = null;
            foreach (IConnection connection in runtime.ConnectionHub.ListConnections())
            {
                address = connection.NetworkEndpoint?.Address;
            }

            await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token).ConfigureAwait(false);
            return address;
        }
        finally
        {
            await runtime.Application.DeactivateAsync(CancellationToken.None).ConfigureAwait(false);
            await runtime.DisposeAsync().ConfigureAwait(false);

            // Do not leave the 16-connection guard registered for the next host in the process.
            _ = SingletonBase<InstanceManager>.Instance.RemoveInstance(typeof(IConnectionGuard));
            _ = SingletonBase<InstanceManager>.Instance.RemoveInstance(typeof(ConnectionGuard));
            _ = SingletonBase<InstanceManager>.Instance.RemoveInstance(typeof(IProofOfWorkPolicy));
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

    // The connection guard is a process-wide singleton that reloads the trusted-proxy file through a file watcher
    // (one host per process in production). Wait until it reflects this host's list; the token is a hang guard only.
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
