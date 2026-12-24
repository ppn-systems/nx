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

/// <summary>The host starts the reminder worker.</summary>
[Collection("NxHostWebSocket")]
[Trait("Category", "Integration")]
public sealed class ReminderHostIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "nx-reminder-host-" + Guid.NewGuid().ToString("N"));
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
    public async Task StartingTheHost_FiresAReminderThatCameDueWhileItWasDown()
    {
        Guid organization = Guid.CreateVersion7();
        Guid member = Guid.CreateVersion7();
        Guid room = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization}', 'reminder', 'School', 1)").ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{organization}', '{member}', 'Member', 1, 2)").ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO room (organization_id, id, kind, name, created_by) VALUES ('{organization}', '{room}', 2, 'room', '{member}')").ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO room_board_item (organization_id, id, room_id, author_id, kind, title, due_at) VALUES ('{organization}', '{Guid.CreateVersion7()}', '{room}', '{member}', 2, 'Title', now() - interval '1 minute')").ConfigureAwait(true);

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

        long fired = 0;
        while (fired == 0 && !stop.IsCancellationRequested && !host.IsCompleted)
        {
            fired = await this.CountAsync("SELECT count(*) FROM room_board_item WHERE fired_at IS NOT NULL").ConfigureAwait(true);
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

        Assert.Equal(1L, fired);
        Assert.Equal(1L, await this.CountAsync("SELECT count(*) FROM message WHERE body = 'reminder.due'").ConfigureAwait(true));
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
