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
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Sessions;
using Nx.Application.Tests.Push;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Push;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Sessions;
using Nx.Domain.Push;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Infrastructure.Persistence.Identity.Sessions;
using Nx.Infrastructure.Persistence.Push;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions;

/// <summary>The open-session pass against PostgreSQL, under the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class OpenSessionPassIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();

    // Whole seconds, so that values survive the microsecond precision of timestamptz.
    private readonly FakeTimeProvider _time = new(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 60));

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private string _runtimeConnectionString = string.Empty;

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
        _runtimeConnectionString = runtime.ConnectionString;
        _runtime = PostgresDataSourceFactory.Create(_runtimeConnectionString);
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

    private static async Task<IReadOnlyList<DeviceSessionId>?> AsOptional(Task<IReadOnlyList<DeviceSessionId>> revocation)
        => await revocation.ConfigureAwait(false);

    private static async Task<IReadOnlyList<DeviceSessionId>?> AsOptional(Task<DataSubjectMemberScrub> scrub)
        => (await scrub.ConfigureAwait(false)).RevokedSessions;

    // The pass reads the rows in the order they lie in the table and the revocation or erasure through the index in device_id order, and
    // the devices are numbered against that. The row in the middle is held until both statements wait.
    [Theory]
    [InlineData("all")]
    [InlineData("others")]
    [InlineData("erasure")]
    public async Task RevocationOverlappingThePass_OnRowsInOppositeOrder_RevokesEverySession(string kind)
    {
        bool keepOne = kind == "others";
        OpenSession first = await this.SeedSessionAsync("overlap", idleDays: 5, Id(1), Id(9)).ConfigureAwait(true);
        OpenSession second = await this.SeedSiblingAsync(first, Id(2), Id(8)).ConfigureAwait(true);
        OpenSession third = await this.SeedSiblingAsync(first, Id(3), Id(7)).ConfigureAwait(true);
        OpenSession kept = await this.SeedSiblingAsync(first, Id(4), Id(6)).ConfigureAwait(true);
        NpgsqlDataSource inTableOrder = this.RuntimeDataSource("-c enable_indexscan=off -c enable_bitmapscan=off");
        NpgsqlDataSource inDeviceOrder = this.RuntimeDataSource("-c enable_seqscan=off -c enable_bitmapscan=off");
        await using (inTableOrder.ConfigureAwait(true))
        await using (inDeviceOrder.ConfigureAwait(true))
        {
            PostgresDeviceSessionStore passStore = new(inTableOrder);
            PostgresDeviceSessionStore store = new(inDeviceOrder);
            DateTimeOffset now = _time.GetUtcNow();
            // Only an active member may change the password; the seeded one is still invited.
            await this.ExecAsync($"UPDATE member SET status = {(int)MemberStatus.Active} WHERE organization_id = '{first.OrganizationId.Value}' AND id = '{first.MemberId.Value}';").ConfigureAwait(true);
            MemberRecord member = (await new PostgresIdentityStores(inDeviceOrder).Members.GetMemberAsync(first.OrganizationId, first.MemberId).ConfigureAwait(true))!;
            Task<IReadOnlyList<DeviceSessionId>> pass;
            Task<IReadOnlyList<DeviceSessionId>?> revocation;
            NpgsqlConnection other = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
            await using (other.ConfigureAwait(true))
            {
                NpgsqlTransaction transaction = await other.BeginTransactionAsync().ConfigureAwait(true);
                await using (transaction.ConfigureAwait(true))
                {
                    using NpgsqlCommand hold = new(
                        $"SELECT 1 FROM device_session WHERE organization_id = '{first.OrganizationId.Value}' AND id = '{second.SessionId.Value}' FOR UPDATE;",
                        other,
                        transaction);
                    _ = await hold.ExecuteScalarAsync().ConfigureAwait(true);

                    pass = passStore.RenewOpenSessionsAsync(
                        first.OrganizationId, [first.SessionId, second.SessionId, third.SessionId], now, now.AddDays(30), now.AddDays(29));
                    await this.WaitForLockWaiterAsync(1).ConfigureAwait(true);
                    revocation = kind switch
                    {
                        "all" => AsOptional(store.RevokeAllMemberSessionsAsync(
                            first.OrganizationId,
                            first.MemberId,
                            SessionRevokeReason.AdminRevoked,
                            now,
                            AuditLogEntry.Create(first.OrganizationId, first.MemberId, AuditAction.SessionRevoked, now, targetMemberId: first.MemberId))),
                        "others" => store.ChangeOwnPasswordAsync(
                            first.OrganizationId,
                            member,
                            "changed",
                            kept.SessionId,
                            SessionRevokeReason.UserSignOut,
                            now,
                            AuditLogEntry.Create(first.OrganizationId, first.MemberId, AuditAction.PasswordChanged, now, targetMemberId: first.MemberId)),
                        _ => AsOptional(new PostgresDataSubjectErasureStore(inDeviceOrder).ScrubMemberAsync(
                            first.OrganizationId, first.MemberId, now, (byte)SessionRevokeReason.MemberErased, NoStaffFiles.Deleted)),
                    };
                    await this.WaitForLockWaiterAsync(2).ConfigureAwait(true);
                    await transaction.CommitAsync().ConfigureAwait(true);
                }
            }

            _ = await pass.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
            IReadOnlyList<DeviceSessionId> revoked = (await revocation.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true))!;

            DeviceSessionId[] expected = keepOne
                ? [first.SessionId, second.SessionId, third.SessionId]
                : [first.SessionId, second.SessionId, third.SessionId, kept.SessionId];
            Assert.Equal(expected, revoked.OrderBy(static id => id.Value));
            IReadOnlyList<DeviceSessionRecord> active = await store.ListActiveDeviceSessionsAsync(first.OrganizationId, first.MemberId, now, 10).ConfigureAwait(true);
            Assert.Equal(keepOne ? [kept.SessionId] : [], active.Select(static s => s.Id));
        }
    }

    [Fact]
    public async Task IdleExpiryAtTheAbsoluteExpiry_LastSeenStillMovesOnceADay()
    {
        OpenSession session = await this.SeedSessionAsync("clamped", idleDays: 30).ConfigureAwait(true);
        DateTimeOffset end = _time.GetUtcNow().AddDays(10);
        await this.ExecAsync(
            $"UPDATE device_session SET idle_expires_at = '{end:O}', absolute_expires_at = '{end:O}', last_seen_at = '{_time.GetUtcNow():O}' WHERE organization_id = '{session.OrganizationId.Value}';")
            .ConfigureAwait(true);
        OpenSessionPass pass = this.Pass(new Connections(session));

        _time.Advance(TimeSpan.FromHours(25));
        DateTimeOffset seen = _time.GetUtcNow();
        await pass.RunOnceAsync().ConfigureAwait(true);
        (DateTimeOffset LastSeen, DateTimeOffset Idle, string Version) written = await this.RowAsync(session).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromHours(1));
        await pass.RunOnceAsync().ConfigureAwait(true);

        Assert.Equal((seen, end), (written.LastSeen, written.Idle));
        Assert.Equal(written, await this.RowAsync(session).ConfigureAwait(true));
    }

    [Fact]
    public async Task SecondPassRightAfterARenewal_WritesNothing()
    {
        OpenSession session = await this.SeedSessionAsync("twice", idleDays: 5).ConfigureAwait(true);
        OpenSessionPass pass = this.Pass(new Connections(session));

        await pass.RunOnceAsync().ConfigureAwait(true);
        (DateTimeOffset LastSeen, DateTimeOffset Idle, string Version) written = await this.RowAsync(session).ConfigureAwait(true);
        await pass.RunOnceAsync().ConfigureAwait(true);

        Assert.Equal(_time.GetUtcNow(), written.LastSeen);
        Assert.Equal(written, await this.RowAsync(session).ConfigureAwait(true));
    }

    [Fact]
    public async Task PurgeOfSessions_SkipsARowLockedByAnother_AndTakesItInALaterRun()
    {
        OpenSession locked = await this.SeedSessionAsync("purge", idleDays: 5, Id(1), Id(9)).ConfigureAwait(true);
        _ = await this.SeedSiblingAsync(locked, Id(2), Id(8)).ConfigureAwait(true);
        await this.ExecAsync(
            $"UPDATE device_session SET revoked_at = now() - interval '2 days' WHERE organization_id = '{locked.OrganizationId.Value}';")
            .ConfigureAwait(true);
        PostgresRetentionStore store = new(_runtime!);
        DateTimeOffset cutoff = _time.GetUtcNow().AddDays(-1);
        NpgsqlConnection other = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (other.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await other.BeginTransactionAsync().ConfigureAwait(true);
            await using (transaction.ConfigureAwait(true))
            {
                using NpgsqlCommand hold = new(
                    $"SELECT 1 FROM device_session WHERE organization_id = '{locked.OrganizationId.Value}' AND id = '{locked.SessionId.Value}' FOR UPDATE;",
                    other,
                    transaction);
                _ = await hold.ExecuteScalarAsync().ConfigureAwait(true);

                Assert.Equal(1, await store.PurgeDeviceSessionsAsync(locked.OrganizationId, cutoff, 10).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true));
                await transaction.CommitAsync().ConfigureAwait(true);
            }
        }

        Assert.Equal(1, await store.PurgeDeviceSessionsAsync(locked.OrganizationId, cutoff, 10).ConfigureAwait(true));
    }

    private NpgsqlDataSource RuntimeDataSource(string options)
        => PostgresDataSourceFactory.Create(new NpgsqlConnectionStringBuilder(_runtimeConnectionString) { Options = options }.ConnectionString);

    private OpenSessionPass Pass(IOpenSessionConnections connections)
        => new(new PostgresOrganizationStore(_runtime!), new PostgresDeviceSessionStore(_runtime!), connections, _time, NullLogger.Instance);

    private async Task<OpenSession> SeedSessionAsync(string slug, int idleDays, Guid? sessionId = null, Guid? deviceId = null)
    {
        OpenSession session = new(OrganizationId.NewVersion7(), MemberId.NewVersion7(), new DeviceSessionId(sessionId ?? Guid.CreateVersion7()));
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES ('{session.OrganizationId.Value}', '{slug}-{session.OrganizationId.Value:N}', 'Organization {slug}', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{session.OrganizationId.Value}', '{session.MemberId.Value}', 'Member', 1, 1);
            """).ConfigureAwait(false);
        await this.InsertSessionAsync(session, idleDays, deviceId ?? Guid.NewGuid()).ConfigureAwait(false);
        return session;
    }

    private async Task<OpenSession> SeedSiblingAsync(OpenSession of, Guid sessionId, Guid deviceId)
    {
        OpenSession session = of with { SessionId = new DeviceSessionId(sessionId) };
        await this.InsertSessionAsync(session, 5, deviceId).ConfigureAwait(false);
        return session;
    }

    private Task InsertSessionAsync(OpenSession session, int idleDays, Guid deviceId)
    {
        DateTimeOffset now = _time.GetUtcNow();
        return this.ExecAsync(
            $"""
            INSERT INTO device_session (organization_id, id, member_id, device_id, device_name, token_hash, idle_expires_at, absolute_expires_at)
            VALUES ('{session.OrganizationId.Value}', '{session.SessionId.Value}', '{session.MemberId.Value}', '{deviceId}', 'Phone', '\x00',
                    '{now.AddDays(idleDays):O}', '{now.AddDays(90):O}');
            """);
    }

    private static Guid Id(int n) => new($"00000000-0000-7000-8000-{n:D12}");

    private async Task<(DateTimeOffset LastSeen, DateTimeOffset Idle, string Version)> RowAsync(OpenSession session)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(
            $"SELECT last_seen_at, idle_expires_at, xmin::text FROM device_session WHERE organization_id = '{session.OrganizationId.Value}' AND id = '{session.SessionId.Value}';");
        NpgsqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Assert.True(await reader.ReadAsync().ConfigureAwait(false));
            return (
                await reader.GetFieldValueAsync<DateTimeOffset>(0).ConfigureAwait(false),
                await reader.GetFieldValueAsync<DateTimeOffset>(1).ConfigureAwait(false),
                reader.GetString(2));
        }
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
            INSERT INTO room_member (organization_id, room_id, member_id) VALUES ('{session.OrganizationId.Value}', '{room}', '{session.MemberId.Value}');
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

    private async Task WaitForLockWaiterAsync(int waiters = 1)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        using NpgsqlCommand command = _admin!.CreateCommand(
            "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock';");
        while ((long)(await command.ExecuteScalarAsync(timeout.Token).ConfigureAwait(false))! < waiters)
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
