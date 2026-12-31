// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Host.Configuration;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Host.Tests.Fixtures;

[Collection("NxHostWebSocket")]
public sealed class TestHostTests
{
    [Fact]
    public async Task APortTakenBeforeTheHostBindsIt_IsReplaced()
    {
        string directory = Path.Combine(Path.GetTempPath(), "nx-host-port-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(directory);
        List<ushort> asked = [];
        using TcpListener other = new(IPAddress.Loopback, 0);
        other.Start();
        ushort taken = (ushort)((IPEndPoint)other.LocalEndpoint).Port;

        (HostRuntime runtime, Uri uri) = await TestHost.StartAsync(port =>
        {
            // The first build gets the port another listener holds, as if it had been taken meanwhile.
            asked.Add(asked.Count == 0 ? taken : port);
            return Startup.BuildHost(
                new HostOptions
                {
                    EnvironmentName = "Development",
                    WebSocketHost = "127.0.0.1",
                    WebSocketPort = asked[^1],
                    WebSocketPath = "/ws/",
                    CertificatePath = Path.Combine(directory, "host.cert"),
                },
                NullLogger.Instance);
        }).ConfigureAwait(true);
        try
        {
            Assert.Equal(2, asked.Count);
            Assert.NotEqual(taken, asked[^1]);
            Assert.Equal(asked[^1], uri.Port);
        }
        finally
        {
            await runtime.Application.DeactivateAsync(CancellationToken.None).ConfigureAwait(true);
            await runtime.DisposeAsync().ConfigureAwait(true);
            Directory.Delete(directory, recursive: true);
        }
    }
    [Fact]
    [Trait("Category", "Integration")]
    public async Task APortTakenBeforeThePostgresHostBindsIt_IsReplaced()
    {
        string directory = Path.Combine(Path.GetTempPath(), "nx-host-port-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(directory);
        PostgresTestDatabase postgres = new();
        await postgres.StartAsync().ConfigureAwait(true);
        try
        {
            List<ushort> asked = [];
            using TcpListener other = new(IPAddress.Loopback, 0);
            other.Start();
            ushort taken = (ushort)((IPEndPoint)other.LocalEndpoint).Port;

            (Task host, Uri uri, CancellationTokenSource stop) = await TestHost.RunAsync(
                port =>
                {
                    asked.Add(asked.Count == 0 ? taken : port);
                    return new HostOptions
                    {
                        EnvironmentName = "Development",
                        WebSocketHost = "127.0.0.1",
                        WebSocketPort = asked[^1],
                        WebSocketPath = "/ws/",
                        CertificatePath = Path.Combine(directory, "host.cert"),
                        PostgresConnectionString = postgres.GetConnectionString(),
                    };
                },
                TimeSpan.FromMinutes(3)).ConfigureAwait(true);
            using CancellationTokenSource stopped = stop;

            Assert.Equal(2, asked.Count);
            Assert.NotEqual(taken, asked[^1]);
            Assert.Equal(asked[^1], uri.Port);
            await stop.CancelAsync().ConfigureAwait(true);
            await host.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        }
        finally
        {
            await postgres.DisposeAsync().ConfigureAwait(true);
            Directory.Delete(directory, recursive: true);
        }
    }
}
