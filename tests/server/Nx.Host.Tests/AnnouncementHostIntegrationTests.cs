// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>The real PostgreSQL host, started as production starts it, handles what came due while nothing ran.</summary>
[Trait("Category", "Integration")]
[Collection("NxHostWebSocket")]
public sealed class AnnouncementHostIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "nx-announce-host-" + Guid.NewGuid().ToString("N"));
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
    public async Task StartingTheHost_HandlesAnAnnouncementThatCameDueWhileItWasDown()
    {
        Guid organization = Guid.CreateVersion7();
        Guid member = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization}', 'announce', 'School', 1)").ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{organization}', '{member}', 'Member', 1, 2)").ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO announcement (organization_id, id, author_member_id, title, body, level, starts_at, ends_at, created_at, updated_at) VALUES ('{organization}', '{Guid.CreateVersion7()}', '{member}', 'Title', '', 1, now() - interval '1 minute', now() + interval '1 day', now(), now())").ConfigureAwait(true);

        using CancellationTokenSource stop = new(TimeSpan.FromMinutes(1));
        HostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = FreeTcpPort(),
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            PostgresConnectionString = _postgres.GetConnectionString(),
        };
        Task host = PostgresHost.RunAsync(options, NullLoggerFactory.Instance, NullLogger.Instance, stop);

        long handled = 0;
        while (handled == 0 && !stop.IsCancellationRequested && !host.IsCompleted)
        {
            handled = await this.CountAsync("SELECT count(*) FROM announcement WHERE started_at IS NOT NULL").ConfigureAwait(true);
            await Task.Delay(50).ConfigureAwait(true);
        }

        await stop.CancelAsync().ConfigureAwait(true);
        try
        {
            await host.ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Stopping is how this test ends the host.
        }

        Assert.Equal(1L, handled);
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

    private async Task<long> CountAsync(string sql)
    {
        using NpgsqlCommand command = _dataSource!.CreateCommand(sql);
        return (long)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }
}
