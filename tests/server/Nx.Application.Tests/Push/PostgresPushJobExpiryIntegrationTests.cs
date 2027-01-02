// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Identity.Push;
using Nx.Domain.Identifiers;
using Nx.Domain.Push;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence.Push;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Push;

[Trait("Category", "Integration")]
public sealed class PostgresPushJobExpiryIntegrationTests : IAsyncLifetime
{
    // NX_TEST_POSTGRES_ADMIN_CONNECTION (existing server instead of a container) is honoured by PostgresTestCluster.
    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresPushDeliveryStore? _store;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();

        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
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

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _store = new PostgresPushDeliveryStore(_runtimeDataSource);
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
    public async Task ExpireStalePushJobs_FailsOnlyOldPendingRowsOfThatOrganization()
    {
        (OrganizationId a, MemberId memberA, RoomId roomA) = await this.SeedOrganizationAsync("expa").ConfigureAwait(true);
        (OrganizationId b, MemberId memberB, RoomId roomB) = await this.SeedOrganizationAsync("expb").ConfigureAwait(true);
        Guid old = await this.InsertOutboxAsync(a, memberA, roomA, 1, "2 hours", 1).ConfigureAwait(true);
        Guid fresh = await this.InsertOutboxAsync(a, memberA, roomA, 2, "10 minutes", 1).ConfigureAwait(true);
        Guid sending = await this.InsertOutboxAsync(a, memberA, roomA, 3, "2 hours", 2).ConfigureAwait(true);
        Guid otherOrganization = await this.InsertOutboxAsync(b, memberB, roomB, 1, "2 hours", 1).ConfigureAwait(true);

        PushRecoveryResult result = await _store!.RecoverPushJobsAsync(a, TimeSpan.FromMinutes(5), TimeSpan.FromHours(1)).ConfigureAwait(true);

        Assert.Equal(1, result.Expired);
        Assert.Equal(0, result.Released);
        Assert.Equal(4, await this.StateAsync(a, old).ConfigureAwait(true));
        Assert.Equal(
            "expired",
            await this.ScalarAsync<string>($"SELECT last_error FROM notification_outbox WHERE organization_id = '{a.Value}' AND id = '{old}';").ConfigureAwait(true));
        Assert.Equal(1, await this.StateAsync(a, fresh).ConfigureAwait(true));
        Assert.Equal(2, await this.StateAsync(a, sending).ConfigureAwait(true));
        Assert.Equal(1, await this.StateAsync(b, otherOrganization).ConfigureAwait(true));
    }

    [Fact]
    public async Task RecoverPushJobs_ReleasesStaleThenExpiresOld_InOneCall()
    {
        (OrganizationId a, MemberId memberA, RoomId roomA) = await this.SeedOrganizationAsync("expd").ConfigureAwait(true);
        (OrganizationId b, MemberId memberB, RoomId roomB) = await this.SeedOrganizationAsync("expe").ConfigureAwait(true);
        Guid oldPending = await this.InsertOutboxAsync(a, memberA, roomA, 1, "2 hours", 1).ConfigureAwait(true);
        Guid released = await this.InsertOutboxAsync(a, memberA, roomA, 2, "1 minute", 2).ConfigureAwait(true);
        Guid exhausted = await this.InsertOutboxAsync(a, memberA, roomA, 3, "1 minute", 2).ConfigureAwait(true);
        Guid otherOrganization = await this.InsertOutboxAsync(b, memberB, roomB, 1, "2 hours", 1).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE notification_outbox SET attempts = 1, claimed_at = now() - interval '1 hour' WHERE organization_id = '{a.Value}' AND id = '{released}';").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE notification_outbox SET attempts = 5, claimed_at = now() - interval '1 hour' WHERE organization_id = '{a.Value}' AND id = '{exhausted}';").ConfigureAwait(true);

        PushRecoveryResult result = await _store!.RecoverPushJobsAsync(a, TimeSpan.FromMinutes(5), TimeSpan.FromHours(1)).ConfigureAwait(true);

        Assert.Equal(new PushRecoveryResult(2, 1), result);
        Assert.Equal(4, await this.StateAsync(a, oldPending).ConfigureAwait(true));
        Assert.Equal(
            "expired",
            await this.ScalarAsync<string>($"SELECT last_error FROM notification_outbox WHERE organization_id = '{a.Value}' AND id = '{oldPending}';").ConfigureAwait(true));
        Assert.Equal(1, await this.StateAsync(a, released).ConfigureAwait(true));
        Assert.Equal(4, await this.StateAsync(a, exhausted).ConfigureAwait(true));
        Assert.Equal(
            "retries_exhausted",
            await this.ScalarAsync<string>($"SELECT last_error FROM notification_outbox WHERE organization_id = '{a.Value}' AND id = '{exhausted}';").ConfigureAwait(true));
        Assert.Equal(1, await this.StateAsync(b, otherOrganization).ConfigureAwait(true));
    }

    [Fact]
    public async Task ExpireStalePushJobs_ThenClaim_ReturnsOnlyFreshRows()
    {
        (OrganizationId a, MemberId member, RoomId room) = await this.SeedOrganizationAsync("expc").ConfigureAwait(true);
        _ = await this.InsertOutboxAsync(a, member, room, 1, "2 hours", 1).ConfigureAwait(true);
        Guid fresh = await this.InsertOutboxAsync(a, member, room, 2, "10 minutes", 1).ConfigureAwait(true);

        _ = await _store!.RecoverPushJobsAsync(a, TimeSpan.FromMinutes(5), TimeSpan.FromHours(1)).ConfigureAwait(true);
        IReadOnlyList<PushJob> claimed = await _store!.ClaimPushJobsAsync(a, 100).ConfigureAwait(true);

        Assert.Equal(fresh, Assert.Single(claimed).Entry.Id);
    }

    [Fact]
    public async Task ClaimPushJobs_BacklogAndRetriedJobOfOneOrganization_DoNotAffectOtherOrganization()
    {
        (OrganizationId a, MemberId memberA, RoomId roomA) = await this.SeedOrganizationAsync("bla").ConfigureAwait(true);
        (OrganizationId b, MemberId memberB, RoomId roomB) = await this.SeedOrganizationAsync("blb").ConfigureAwait(true);

        Guid retried = await this.InsertOutboxAsync(a, memberA, roomA, 1, "1 second", 1).ConfigureAwait(true);
        IReadOnlyList<PushJob> first = await _store!.ClaimPushJobsAsync(a, 1).ConfigureAwait(true);
        Assert.Equal(retried, Assert.Single(first).Entry.Id);
        await _store!.RecordPushOutcomesAsync(a, [new PushJobOutcome { OutboxId = retried, State = PushDeliveryState.Pending, FailureCode = "timeout", DueAt = DateTimeOffset.UtcNow.AddHours(1) }]).ConfigureAwait(true);

        await this.ExecAsync(
            $"INSERT INTO notification_outbox (organization_id, id, member_id, room_id, seq, reason, due_at) SELECT '{a.Value}', gen_random_uuid(), '{memberA.Value}', '{roomA.Value}', g + 100, 1, now() - interval '1 second' FROM generate_series(1, 150) g;").ConfigureAwait(true);
        Guid bRow = await this.InsertOutboxAsync(b, memberB, roomB, 1, "1 second", 1).ConfigureAwait(true);

        IReadOnlyList<PushJob> claimedB = await _store.ClaimPushJobsAsync(b, 100).ConfigureAwait(true);
        IReadOnlyList<PushJob> claimedA = await _store.ClaimPushJobsAsync(a, 100).ConfigureAwait(true);

        Assert.Equal(bRow, Assert.Single(claimedB).Entry.Id);
        Assert.Equal(100, claimedA.Count);
        Assert.All(claimedA, j => Assert.Equal(a, j.Entry.OrganizationId));
        Assert.DoesNotContain(claimedA, j => j.Entry.Id == retried);
    }

    [Fact]
    public async Task InvalidateDevice_RemovesItFromClaimedJobsOnlyForItsOwnOrganization()
    {
        (OrganizationId a, MemberId memberA, RoomId roomA) = await this.SeedOrganizationAsync("inva").ConfigureAwait(true);
        (OrganizationId b, _, _) = await this.SeedOrganizationAsync("invb").ConfigureAwait(true);
        Guid session = Guid.CreateVersion7();
        await this.ExecAsync(
            $"INSERT INTO device_session (organization_id, id, member_id, device_id, device_name, token_hash, idle_expires_at, absolute_expires_at) VALUES ('{a.Value}', '{session}', '{memberA.Value}', gen_random_uuid(), 'Phone', '\\x00', now() + interval '1 day', now() + interval '1 day');").ConfigureAwait(true);
        PushDeviceRecord device = await _store!.UpsertDeviceAsync(NewDevice(a, memberA, PushProvider.Fcm, PushPlatform.Android, "tok") with { DeviceSessionId = session }).ConfigureAwait(true);
        _ = await this.InsertOutboxAsync(a, memberA, roomA, 1, "1 second", 1).ConfigureAwait(true);

        await _store.RecordPushOutcomesAsync(b, [InvalidateOnly(device.Id)]).ConfigureAwait(true);
        Assert.Equal(0, await this.ScalarAsync<long>($"SELECT count(*) FROM push_device WHERE id = '{device.Id}' AND invalidated_at IS NOT NULL;").ConfigureAwait(true));

        await _store.RecordPushOutcomesAsync(a, [InvalidateOnly(device.Id)]).ConfigureAwait(true);
        IReadOnlyList<PushJob> claimed = await _store.ClaimPushJobsAsync(a, 100).ConfigureAwait(true);

        Assert.Empty(Assert.Single(claimed).Devices);
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM push_device WHERE id = '{device.Id}' AND invalidated_at IS NOT NULL;").ConfigureAwait(true));
    }

    private static PushDeviceRecord NewDevice(OrganizationId organization, MemberId member, PushProvider provider, PushPlatform platform, string token) => new()
    {
        OrganizationId = organization,
        Id = Guid.CreateVersion7(),
        MemberId = member,
        Provider = provider,
        Platform = platform,
        Token = token,
    };

    private async Task<(OrganizationId Organization, MemberId Member, RoomId Room)> SeedOrganizationAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();
        RoomId room = RoomId.NewVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{organization.Value}', '{member.Value}', 'Member', 1, 1);
            INSERT INTO room (organization_id, id, kind, name, created_by) VALUES ('{organization.Value}', '{room.Value}', 2, 'general', '{member.Value}');
            INSERT INTO room_member (organization_id, room_id, member_id) VALUES ('{organization.Value}', '{room.Value}', '{member.Value}');
            """).ConfigureAwait(false);
        return (organization, member, room);
    }

    private async Task<Guid> InsertOutboxAsync(OrganizationId organization, MemberId member, RoomId room, long seq, string dueAgo, short state)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            $"INSERT INTO notification_outbox (organization_id, id, member_id, room_id, seq, reason, state, due_at, claimed_at) VALUES ('{organization.Value}', '{id}', '{member.Value}', '{room.Value}', {seq}, 1, {state}, now() - interval '{dueAgo}', CASE WHEN {state} = 2 THEN now() ELSE NULL END);")
            .ConfigureAwait(false);
        return id;
    }

    private async Task<short> StateAsync(OrganizationId organization, Guid id)
        => await this.ScalarAsync<short>($"SELECT state FROM notification_outbox WHERE organization_id = '{organization.Value}' AND id = '{id}';").ConfigureAwait(false);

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

    /// <summary>An outcome for no real outbox row that only invalidates <paramref name="deviceId"/> (the batch port has no device-only call).</summary>
    private static PushJobOutcome InvalidateOnly(Guid deviceId)
        => new() { OutboxId = Guid.NewGuid(), State = PushDeliveryState.Failed, FailureCode = "test", InvalidatedDeviceIds = [deviceId] };
}
