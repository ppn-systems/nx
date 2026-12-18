// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Host.Composition;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Omnichannel;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>
/// PostgreSQL-backed tests of inbound retry behaviour: backoff of transient failures, dead-lettering of poison payloads,
/// exactly-once ingestion and tenant isolation, with the real worker, processor and stores.
/// </summary>
[Trait("Category", "Integration")]
public sealed class OmnichannelInboundRetryIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan s_sweepInterval = TimeSpan.FromMinutes(30);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private OmnichannelStores? _stores;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string admin = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(admin);
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);
        await this.ExecAsync(
            """
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                    CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                END IF;
            END
            $$;
            """).ConfigureAwait(false);
        NpgsqlConnectionStringBuilder runtime = new(admin) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtime.ConnectionString);
        _stores = OmnichannelComposition.CreateStores(_runtimeDataSource);
    }

    public async Task DisposeAsync()
    {
        if (_runtimeDataSource is not null)
        {
            await _runtimeDataSource.DisposeAsync().ConfigureAwait(false);
        }

        if (_adminDataSource is not null)
        {
            await _adminDataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task InboundWorker_TransientFailureNTimes_IsRetriedLaterAndIngestedExactlyOnce()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("transient").ConfigureAwait(true);
        FlakyInboundMessageStore flaky = new(_stores!.InboundMessages, failures: 3);
        using OmnichannelInboundWorker worker = this.CreateWorker(flaky, new RecordingLogger());
        await this.EnqueueAsync(org, account, "m1", Payload(1, "m1", 0)).ConfigureAwait(true);

        for (int round = 1; round <= 3; round++)
        {
            int created = await worker.ProcessOrganizationAsync(org, CancellationToken.None).ConfigureAwait(true);

            Assert.Equal(0, created);
            Assert.Equal(round, flaky.Calls);
            Assert.True(await this.ScalarAsync<bool>($"SELECT processed_at IS NULL AND next_attempt_at > now() FROM omni_inbound_event WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
            Assert.Equal("InvalidOperationException", await this.ScalarAsync<string>($"SELECT last_error FROM omni_inbound_event WHERE organization_id = '{org.Value}';").ConfigureAwait(true));

            _ = await worker.ProcessOrganizationAsync(org, CancellationToken.None).ConfigureAwait(true);
            Assert.Equal(round, flaky.Calls);
            await this.MakeDueAsync(org).ConfigureAwait(true);
        }

        int ingested = await worker.ProcessOrganizationAsync(org, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, ingested);
        Assert.Equal(4, flaky.Calls);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT processed_at IS NOT NULL FROM omni_inbound_event WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
        _ = Assert.Single(_realtime.Messages);
    }

    [Fact]
    public async Task InboundWorker_PoisonPayload_IsDeadLetteredOnceAndNeverReclaimed()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("poison").ConfigureAwait(true);
        RecordingLogger logger = new();
        using OmnichannelInboundWorker worker = this.CreateWorker(_stores!.InboundMessages, logger);
        await this.EnqueueAsync(org, account, "v99", Payload(99, "m1", 0)).ConfigureAwait(true);

        for (int i = 0; i < 3; i++)
        {
            _ = await worker.ProcessOrganizationAsync(org, CancellationToken.None).ConfigureAwait(true);
        }

        Assert.Equal(1, await this.ScalarAsync<short>($"SELECT attempts FROM omni_inbound_event WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT dead_lettered_at IS NOT NULL AND processed_at IS NULL FROM omni_inbound_event WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
        Assert.Equal("unsupported_payload_version", await this.ScalarAsync<string>($"SELECT last_error FROM omni_inbound_event WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
        Assert.Empty(_realtime.Messages);

        Guid eventId = await this.ScalarAsync<Guid>($"SELECT id FROM omni_inbound_event WHERE organization_id = '{org.Value}';").ConfigureAwait(true);
        string entry = Assert.Single(logger.Entries, static e => e.EventId == 3105).Text;
        Assert.Contains(org.Value.ToString(), entry, StringComparison.Ordinal);
        Assert.Contains(eventId.ToString(), entry, StringComparison.Ordinal);
        Assert.Contains("Attempts=1", entry, StringComparison.Ordinal);
        Assert.Contains("unsupported_payload_version", entry, StringComparison.Ordinal);
        Assert.DoesNotContain("xin chào", entry, StringComparison.Ordinal);
        Assert.DoesNotContain("Khách", entry, StringComparison.Ordinal);
        Assert.DoesNotContain("thread-", entry, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InboundWorker_RetriedEventWhoseMessageAlreadyExists_CreatesNothingAndPublishesNothing()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("replayed").ConfigureAwait(true);
        FlakyInboundMessageStore flaky = new(_stores!.InboundMessages, failures: 0);
        using OmnichannelInboundWorker worker = this.CreateWorker(flaky, new RecordingLogger());
        await this.EnqueueAsync(org, account, "m1", Payload(1, "m1", 0)).ConfigureAwait(true);
        Assert.Equal(1, await worker.ProcessOrganizationAsync(org, CancellationToken.None).ConfigureAwait(true));

        flaky.FailNext(1);
        await this.EnqueueAsync(org, account, "history:m1", Payload(1, "m1", 0)).ConfigureAwait(true);
        Assert.Equal(0, await worker.ProcessOrganizationAsync(org, CancellationToken.None).ConfigureAwait(true));
        await this.MakeDueAsync(org).ConfigureAwait(true);
        int created = await worker.ProcessOrganizationAsync(org, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(0, created);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{org.Value}' AND processed_at IS NOT NULL;").ConfigureAwait(true));
        _ = Assert.Single(_realtime.Messages);
    }

    [Fact]
    public async Task InboundWorker_TwoWorkersOnTheSameOrganization_ProcessEachEventExactlyOnce()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("two-workers").ConfigureAwait(true);
        for (int i = 0; i < 10; i++)
        {
            await this.EnqueueAsync(org, account, "m" + i, Payload(1, "m" + i, i)).ConfigureAwait(true);
        }

        using OmnichannelInboundWorker first = this.CreateWorker(_stores!.InboundMessages, new RecordingLogger());
        using OmnichannelInboundWorker second = this.CreateWorker(_stores.InboundMessages, new RecordingLogger());
        int[] created = await Task.WhenAll(
            first.ProcessOrganizationAsync(org, CancellationToken.None),
            second.ProcessOrganizationAsync(org, CancellationToken.None)).ConfigureAwait(true);

        Assert.Equal(10, created.Sum());
        Assert.Equal(10L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{org.Value}' AND (attempts <> 1 OR processed_at IS NULL);").ConfigureAwait(true));
        Assert.Equal(10, _realtime.Messages.Count);
    }

    [Fact]
    public async Task InboundWorker_OtherOrganizationsEvents_AreNeitherClaimedNorDeadLettered()
    {
        (OrganizationId orgA, Guid accountA) = await this.SeedAccountAsync("iso-a").ConfigureAwait(true);
        (OrganizationId orgB, Guid accountB) = await this.SeedAccountAsync("iso-b").ConfigureAwait(true);
        await this.EnqueueAsync(orgA, accountA, "v99", Payload(99, "m1", 0)).ConfigureAwait(true);
        await this.EnqueueAsync(orgB, accountB, "m1", Payload(1, "m1", 0)).ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker(_stores!.InboundMessages, new RecordingLogger());

        Assert.Equal(1, await worker.ProcessOrganizationAsync(orgB, CancellationToken.None).ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT attempts = 0 AND claimed_at IS NULL AND dead_lettered_at IS NULL AND last_error = '' FROM omni_inbound_event WHERE organization_id = '{orgA.Value}';").ConfigureAwait(true));

        _ = await worker.ProcessOrganizationAsync(orgA, CancellationToken.None).ConfigureAwait(true);
        Assert.True(await this.ScalarAsync<bool>($"SELECT dead_lettered_at IS NOT NULL FROM omni_inbound_event WHERE organization_id = '{orgA.Value}';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT processed_at IS NOT NULL AND dead_lettered_at IS NULL AND attempts = 1 FROM omni_inbound_event WHERE organization_id = '{orgB.Value}';").ConfigureAwait(true));
        Assert.Equal(0, await _stores.InboundEvents.CountDeadLetteredInboundEventsAsync(orgB).ConfigureAwait(true));
    }

    [Fact]
    public async Task InboundWorker_Sweep_LogsDeadLetterBacklogAtMostOncePerHourPerOrganization()
    {
        (OrganizationId orgA, Guid accountA) = await this.SeedAccountAsync("backlog-a").ConfigureAwait(true);
        (OrganizationId orgB, _) = await this.SeedAccountAsync("backlog-b").ConfigureAwait(true);
        RecordingLogger logger = new();
        using OmnichannelInboundWorker worker = this.CreateWorker(_stores!.InboundMessages, logger);
        await this.EnqueueAsync(orgA, accountA, "v99", Payload(99, "m1", 0)).ConfigureAwait(true);

        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);
        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        LogEntry first = Assert.Single(logger.Entries, static e => e.EventId == 3106);
        Assert.Contains(orgA.Value.ToString(), first.Text, StringComparison.Ordinal);
        Assert.Contains("Count=1", first.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(orgB.Value.ToString(), first.Text, StringComparison.Ordinal);

        _time.Advance(TimeSpan.FromHours(1));
        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(2, logger.Entries.Count(static e => e.EventId == 3106));
        Assert.DoesNotContain(logger.Entries, e => e.EventId == 3106 && e.Text.Contains(orgB.Value.ToString(), StringComparison.Ordinal));
    }

    private static string Payload(int version, string messageId, int customer)
        => JsonSerializer.Serialize(
            new ZaloInboundPayload(
                version,
                "thread-" + customer.ToString(CultureInfo.InvariantCulture),
                "uid-" + customer.ToString(CultureInfo.InvariantCulture),
                "Khách Hàng",
                messageId,
                "cli-" + messageId,
                "chat.text",
                1_800_000_000_000,
                false,
                "xin chào",
                []),
            OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);

    private OmnichannelInboundWorker CreateWorker(IInboundMessageStore inboundMessages, ILogger logger)
        => new(
            _stores!.Registry,
            _stores.InboundEvents,
            inboundMessages,
            _stores.Media,
            _stores.Conversations,
            _stores.Messages,
            _stores.MessageStates,
            new IdleListener(), _realtime, _time, s_sweepInterval, logger);

    private async Task EnqueueAsync(OrganizationId org, Guid account, string key, string payload)
        => Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(org, account, "msg:" + key, payload).ConfigureAwait(false));

    private Task MakeDueAsync(OrganizationId org)
        => this.ExecAsync($"UPDATE omni_inbound_event SET next_attempt_at = now() - interval '1 second' WHERE organization_id = '{org.Value}' AND processed_at IS NULL;");

    private async Task<(OrganizationId Org, Guid AccountId)> SeedAccountAsync(string slug)
    {
        OrganizationId org = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{org.Value}', '{slug}-{org.Value:N}', 'Org {slug}', 1);")
            .ConfigureAwait(false);
        Guid accountId = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = org,
            Id = accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return (org, accountId);
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            object? value = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            return (T)value!;
        }
    }

    private sealed class IdleListener : IPostgresNotificationListener
    {
        public Task RunAsync(
            IReadOnlyList<string> channels,
            Func<string, string, CancellationToken, Task> onNotification,
            Func<CancellationToken, Task> onConnected,
            CancellationToken ct)
            => Task.Delay(Timeout.Infinite, ct);
    }

    private sealed class FlakyInboundMessageStore(IInboundMessageStore inner, int failures) : IInboundMessageStore
    {
        private int _remainingFailures = failures;
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public void FailNext(int count) => Volatile.Write(ref _remainingFailures, count);

        public Task<ApplyInboundResult> ApplyInboundMessageAsync(OrganizationId organizationId, InboundMessageInput input, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _calls);
            if (Interlocked.Decrement(ref _remainingFailures) >= 0)
            {
                throw new InvalidOperationException("injected transient failure");
            }

            Volatile.Write(ref _remainingFailures, 0);
            return inner.ApplyInboundMessageAsync(organizationId, input, ct);
        }
    }

    private readonly record struct LogEntry(int EventId, string Text);

    private sealed class RecordingLogger : ILogger
    {
        private readonly List<LogEntry> _entries = [];

        public IReadOnlyList<LogEntry> Entries
        {
            get
            {
                lock (_entries)
                {
                    return [.. _entries];
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_entries)
            {
                _entries.Add(new LogEntry(eventId.Id, formatter(state, exception)));
            }
        }
    }
}
