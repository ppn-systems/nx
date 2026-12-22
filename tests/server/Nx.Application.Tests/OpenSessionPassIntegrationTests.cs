// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Push;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Push;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>The open-session pass against PostgreSQL, under the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class OpenSessionPassIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();

    // Whole seconds, so that values survive the microsecond precision of timestamptz.
    private readonly FakeTimeProvider _time = new(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 60));

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnectionString = _postgres.GetConnectionString();
        _admin = PostgresDataSourceFactory.Create(adminConnectionString);
        await SqlMigrationRunner.MigrateAsync(_admin).ConfigureAwait(false);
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
        NpgsqlConnectionStringBuilder runtime = new(adminConnectionString) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtime = PostgresDataSourceFactory.Create(runtime.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (_admin is not null)
        {
            await _admin.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task ConnectionOpenForMoreThanTheIdleLifetime_KeepsItsPushes()
    {
        OpenSession open = await this.SeedSessionAsync("open", idleDays: 30).ConfigureAwait(true);
        OpenSession closed = await this.SeedSessionAsync("closed", idleDays: 30).ConfigureAwait(true);
        PostgresPushDeliveryStore push = new(_runtime!, _time);
        await this.RegisterDeviceAndQueueAsync(push, open).ConfigureAwait(true);
        await this.RegisterDeviceAndQueueAsync(push, closed).ConfigureAwait(true);
        Connections connections = new(open);
        OpenSessionPass pass = this.Pass(connections);

        for (int day = 0; day < 45; day++)
        {
            _time.Advance(TimeSpan.FromDays(1));
            await pass.RunOnceAsync().ConfigureAwait(true);
        }

        _ = Assert.Single(Assert.Single(await push.ClaimPushJobsAsync(open.OrganizationId, 100).ConfigureAwait(true)).Devices);
        Assert.Empty(Assert.Single(await push.ClaimPushJobsAsync(closed.OrganizationId, 100).ConfigureAwait(true)).Devices);
        Assert.Empty(connections.Closed);
    }

    [Fact]
    public async Task PassOfOneOrganization_NeitherReadsNorChangesSessionsOfAnother()
    {
        OpenSession a = await this.SeedSessionAsync("iso-a", idleDays: 10).ConfigureAwait(true);
        OpenSession b = await this.SeedSessionAsync("iso-b", idleDays: 10).ConfigureAwait(true);
        DateTimeOffset before = await this.IdleExpiryAsync(b).ConfigureAwait(true);
        PostgresDeviceSessionStore store = new(_runtime!);
        DateTimeOffset now = _time.GetUtcNow();

        IReadOnlyList<DeviceSessionId> live = await store.RenewOpenSessionsAsync(
            a.OrganizationId, [a.SessionId, b.SessionId], now, now.AddDays(30), now.AddDays(29)).ConfigureAwait(true);

        Assert.Equal([a.SessionId], live);
        Assert.Equal(before, await this.IdleExpiryAsync(b).ConfigureAwait(true));
        Assert.Equal(now.AddDays(30), await this.IdleExpiryAsync(a).ConfigureAwait(true));
    }

    [Theory]
    [InlineData("revoked_at = now(), revocation_epoch = revocation_epoch + 1")]
    [InlineData("idle_expires_at = idle_expires_at + interval '27 days'")]
    public async Task RevocationOrResumeCommittingBetweenReadAndWrite_Wins(string concurrentChange)
    {
        OpenSession session = await this.SeedSessionAsync("race", idleDays: 5).ConfigureAwait(true);
        Connections connections = new(session);
        DateTimeOffset expected;
        Task run;
        NpgsqlConnection other = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (other.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await other.BeginTransactionAsync().ConfigureAwait(true);
            await using (transaction.ConfigureAwait(true))
            {
                using NpgsqlCommand change = new(
                    $"UPDATE device_session SET {concurrentChange} WHERE organization_id = '{session.OrganizationId.Value}' AND id = '{session.SessionId.Value}' RETURNING idle_expires_at;",
                    other,
                    transaction);
                expected = new DateTimeOffset((DateTime)(await change.ExecuteScalarAsync().ConfigureAwait(true))!, TimeSpan.Zero);

                run = this.Pass(connections).RunOnceAsync();
                await this.WaitForLockWaiterAsync().ConfigureAwait(true);
                await transaction.CommitAsync().ConfigureAwait(true);
            }
        }

        await run.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Equal(expected, await this.IdleExpiryAsync(session).ConfigureAwait(true));
        Assert.Empty(connections.Closed);
    }

    private OpenSessionPass Pass(IOpenSessionConnections connections)
        => new(new PostgresDeviceSessionStore(_runtime!), connections, _time, NullLogger.Instance);

    private async Task<OpenSession> SeedSessionAsync(string slug, int idleDays)
    {
        OpenSession session = new(OrganizationId.NewVersion7(), MemberId.NewVersion7(), DeviceSessionId.NewVersion7());
        DateTimeOffset now = _time.GetUtcNow();
        using NpgsqlCommand command = _admin!.CreateCommand(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES ('{session.OrganizationId.Value}', '{slug}-{session.OrganizationId.Value:N}', 'Organization {slug}', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{session.OrganizationId.Value}', '{session.MemberId.Value}', 'Member', 1, 1);
            INSERT INTO device_session (organization_id, id, member_id, device_id, device_name, token_hash, idle_expires_at, absolute_expires_at)
            VALUES ('{session.OrganizationId.Value}', '{session.SessionId.Value}', '{session.MemberId.Value}', gen_random_uuid(), 'Phone', '\x00',
                    '{now.AddDays(idleDays):O}', '{now.AddDays(90):O}');
            """);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        return session;
    }

    private async Task RegisterDeviceAndQueueAsync(PostgresPushDeliveryStore push, OpenSession session)
    {
        _ = await push.UpsertDeviceAsync(new PushDeviceRecord
        {
            OrganizationId = session.OrganizationId,
            Id = Guid.CreateVersion7(),
            MemberId = session.MemberId,
            DeviceSessionId = session.SessionId.Value,
            Provider = PushProvider.Fcm,
            Platform = PushPlatform.Android,
            Token = session.SessionId.Value.ToString("N"),
        }).ConfigureAwait(false);
        Guid room = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO room (organization_id, id, kind, name, created_by) VALUES ('{session.OrganizationId.Value}', '{room}', 2, 'general', '{session.MemberId.Value}');
            INSERT INTO notification_outbox (organization_id, id, member_id, room_id, seq, reason, due_at)
            VALUES ('{session.OrganizationId.Value}', '{Guid.CreateVersion7()}', '{session.MemberId.Value}', '{room}', 1, 1, now() - interval '1 second');
            """).ConfigureAwait(false);
    }

    private async Task<DateTimeOffset> IdleExpiryAsync(OpenSession session)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(
            $"SELECT idle_expires_at FROM device_session WHERE organization_id = '{session.OrganizationId.Value}' AND id = '{session.SessionId.Value}';");
        return new DateTimeOffset((DateTime)(await command.ExecuteScalarAsync().ConfigureAwait(false))!, TimeSpan.Zero);
    }

    private async Task WaitForLockWaiterAsync()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        using NpgsqlCommand command = _admin!.CreateCommand(
            "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock';");
        while ((long)(await command.ExecuteScalarAsync(timeout.Token).ConfigureAwait(false))! == 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token).ConfigureAwait(false);
        }
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private sealed class Connections(params OpenSession[] open) : IOpenSessionConnections
    {
        public List<OpenSession> Closed { get; } = [];

        public IReadOnlyCollection<OpenSession> ListOpenSessions() => [.. open.Except(this.Closed)];

        public Task CloseSessionAsync(OpenSession session, CancellationToken ct = default)
        {
            this.Closed.Add(session);
            return Task.CompletedTask;
        }
    }
}
