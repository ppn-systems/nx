// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nalix.Codec.Security.Hashing;
using Npgsql;
using Nx.Contracts.Common;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Nx.Socket.Connection;
using Nx.Socket.Identity;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>The real PostgreSQL host, composed as production composes it, gives a member their stored value.</summary>
[Trait("Category", "Integration")]
[Collection("NxHostWebSocket")]
public sealed class LocalDataKeyShareHostIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "nx-share-host-" + Guid.NewGuid().ToString("N"));
    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _dataSource = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
        _ = Directory.CreateDirectory(_tempDir);
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task AMember_GetsTheValueTheHostStored()
    {
        TestPbkdf2Config.EnsureFastIterations();
        Guid organization = Guid.CreateVersion7();
        Guid member = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization}', 'share-host', 'School', 1)").ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, email_normalized, password_hash, organization_role, status) VALUES ('{organization}', '{member}', 'Member', 'member@share.vn', '{Pbkdf2.Encoded.Hash("Test-Password-123!")}', 1, 2)").ConfigureAwait(true);

        using CancellationTokenSource stop = new(TimeSpan.FromMinutes(1));
        ushort port = FreeTcpPort();
        HostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            PostgresConnectionString = _postgres.GetConnectionString(),
        };
        Task host = PostgresHost.RunAsync(options, NullLoggerFactory.Instance, NullLogger.Instance, stop);
        try
        {
            SocketSession session = await ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws/"), host, stop.Token).ConfigureAwait(true);
            await using (session.ConfigureAwait(true))
            {
                SignInWithPasswordOutcome signIn = await session.DeviceSessions
                    .SignInWithPasswordAsync("share-host", "member@share.vn", "Test-Password-123!", Guid.NewGuid(), "Desktop")
                    .ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, signIn.Status);

                LocalDataKeyShareOutcome outcome = await session.DeviceSessions.GetLocalDataKeyShareAsync().ConfigureAwait(true);

                Assert.Equal(LocalDataKeyShareResult.Received, outcome.Result);
                using NpgsqlCommand read = _dataSource!.CreateCommand($"SELECT key_share FROM local_data_key_share WHERE member_id = '{member}'");
                Assert.Equal((byte[]?)await read.ExecuteScalarAsync().ConfigureAwait(true), outcome.KeyShare);
            }
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(true);
            try
            {
                await host.ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                // Stopping is how this test ends the host.
            }
        }
    }

    private static async Task<SocketSession> ConnectAsync(Uri uri, Task host, CancellationToken ct)
    {
        while (true)
        {
            if (host.IsCompleted)
            {
                await host.ConfigureAwait(false);
                Assert.Fail("the host stopped before a connection was made");
            }

            ct.ThrowIfCancellationRequested();
            SocketSession? session = null;
            try
            {
                session = new SocketSession(new SocketSessionOptions
                {
                    WebSocketUri = uri,
                    ServerPublicKeyHex = Startup.GetServerPublicKeyHex(),
                    Platform = ClientPlatform.Windows,
                    Build = "test-share-host",
                });
                if ((await session.ConnectAndNegotiateAsync(ct).ConfigureAwait(false)).IsOk)
                {
                    return session;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Not listening yet.
            }

            if (session is not null)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }

            await Task.Delay(100, ct).ConfigureAwait(false);
        }
    }

    private static ushort FreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _dataSource!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }
}
