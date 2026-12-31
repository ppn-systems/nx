// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Xunit;

namespace Nx.Host.Tests.Protocol;

[Collection("NxHostWebSocket")]
public sealed class WebSocketOriginIntegrationTests
{
    private const string AllowedOrigin = "https://admin.example.com";

    [Fact]
    public async Task Upgrade_AllowedOrigin_Succeeds()
        => Assert.Equal(WebSocketState.Open, await UpgradeAsync([AllowedOrigin], AllowedOrigin).ConfigureAwait(true));

    [Fact]
    public async Task Upgrade_OtherOrigin_IsRejected()
        => Assert.Equal(WebSocketState.None, await UpgradeAsync([AllowedOrigin], "https://evil.example").ConfigureAwait(true));

    [Fact]
    public async Task Upgrade_OriginWithDifferentCase_IsAcceptedByNalix()
        => Assert.Equal(WebSocketState.Open, await UpgradeAsync([AllowedOrigin], "https://ADMIN.example.com").ConfigureAwait(true));

    [Fact]
    public async Task Upgrade_NoOriginHeader_Succeeds()
        => Assert.Equal(WebSocketState.Open, await UpgradeAsync([AllowedOrigin], origin: null).ConfigureAwait(true));

    [Fact]
    public async Task Upgrade_EmptyAllowList_AcceptsAnyOrigin()
        => Assert.Equal(WebSocketState.Open, await UpgradeAsync([], "https://evil.example").ConfigureAwait(true));

    /// <summary>Returns <see cref="WebSocketState.Open"/> when the upgrade succeeds, <see cref="WebSocketState.None"/> when refused.</summary>
    private static async Task<WebSocketState> UpgradeAsync(string[] allowedOrigins, string? origin)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "nx-host-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(tempDir);

        HostOptions Options(ushort port) => new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "*",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(tempDir, "host.cert"),
            MaxConnections = 16,
            WebSocketAllowedOrigins = allowedOrigins,
        };

        ILogger logger = NullLogger.Instance;
        (HostRuntime runtime, Uri uri) = await TestHost.StartAsync(port => Startup.BuildHost(Options(port), logger)).ConfigureAwait(false);
        try
        {

            using ClientWebSocket socket = new();
            if (origin is not null)
            {
                socket.Options.SetRequestHeader("Origin", origin);
            }

            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
            try
            {
                await socket.ConnectAsync(uri, cts.Token).ConfigureAwait(false);
            }
            catch (WebSocketException)
            {
                return WebSocketState.None;
            }

            return socket.State;
        }
        finally
        {
            await runtime.Application.DeactivateAsync(CancellationToken.None).ConfigureAwait(false);
            await runtime.DisposeAsync().ConfigureAwait(false);
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch (IOException)
            {
                // Ignore temp cleanup races.
            }
        }
    }
}
