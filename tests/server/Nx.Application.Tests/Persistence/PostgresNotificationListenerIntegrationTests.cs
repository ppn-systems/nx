// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Persistence;

[Trait("Category", "Integration")]
public sealed class PostgresNotificationListenerIntegrationTests : IAsyncLifetime
{
    private const string Channel = "nx_listener_test";
    private const string ListenerAppName = "nx-listener-test";

    private readonly PostgresTestDatabase _postgres = new(empty: true);

    private NpgsqlDataSource? _adminDataSource;
    private string _listenerConnectionString = string.Empty;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
        _listenerConnectionString = new NpgsqlConnectionStringBuilder(adminConnStr) { ApplicationName = ListenerAppName }.ConnectionString;
    }

    public async Task DisposeAsync()
    {
        if (_adminDataSource is not null)
        {
            await _adminDataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task ReceivesNotification()
    {
        PostgresNotificationListener listener = new(_listenerConnectionString);
        TaskCompletionSource connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<(string Channel, string Payload)> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(60));

        Task run = listener.RunAsync(
            [Channel],
            (channel, payload, token) =>
            {
                _ = received.TrySetResult((channel, payload));
                return Task.CompletedTask;
            },
            token =>
            {
                _ = connected.TrySetResult();
                return Task.CompletedTask;
            },
            cts.Token);

        await connected.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        await this.NotifyAsync("organization:id").ConfigureAwait(true);

        (string Channel, string Payload) message = await received.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        Assert.Equal(Channel, message.Channel);
        Assert.Equal("organization:id", message.Payload);

        await cts.CancelAsync().ConfigureAwait(true);
        await run.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
    }

    [Fact]
    public async Task CallsOnConnected_AfterReconnect()
    {
        PostgresNotificationListener listener = new(_listenerConnectionString);
        int connectCount = 0;
        TaskCompletionSource first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<string> afterReconnect = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(90));

        Task run = listener.RunAsync(
            [Channel],
            (channel, payload, token) =>
            {
                _ = afterReconnect.TrySetResult(payload);
                return Task.CompletedTask;
            },
            token =>
            {
                int n = Interlocked.Increment(ref connectCount);
                _ = (n == 1 ? first : second).TrySetResult();
                return Task.CompletedTask;
            },
            cts.Token);

        await first.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        NpgsqlConnection admin = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (admin.ConfigureAwait(true))
        {
            using NpgsqlCommand kill = new(
                "SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = current_database() AND application_name = $1 AND pid <> pg_backend_pid();",
                admin);
            _ = kill.Parameters.AddWithValue(ListenerAppName);
            long killed = (long)(await kill.ExecuteScalarAsync().ConfigureAwait(true))!;
            Assert.True(killed >= 1);
        }

        await second.Task.WaitAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(true);
        Assert.True(Volatile.Read(ref connectCount) >= 2);

        await this.NotifyAsync("after-reconnect").ConfigureAwait(true);
        Assert.Equal("after-reconnect", await afterReconnect.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true));

        await cts.CancelAsync().ConfigureAwait(true);
        await run.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
    }

    [Fact]
    public async Task RunAsync_RejectsInvalidChannelNames()
    {
        PostgresNotificationListener listener = new(_listenerConnectionString);
        List<string> bad = ["Bad-Name", "1abc", "has space", "x\"; DROP TABLE y; --", new string('a', 64)];
        foreach (string name in bad)
        {
            _ = await Assert.ThrowsAsync<ArgumentException>(() => listener.RunAsync(
                [name],
                (_, _, _) => Task.CompletedTask,
                _ => Task.CompletedTask,
                CancellationToken.None)).ConfigureAwait(true);
        }
    }

    private async Task NotifyAsync(string payload)
    {
        NpgsqlConnection admin = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (admin.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new("SELECT pg_notify($1, $2);", admin);
            _ = cmd.Parameters.AddWithValue(Channel);
            _ = cmd.Parameters.AddWithValue(payload);
            _ = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        }
    }
}
