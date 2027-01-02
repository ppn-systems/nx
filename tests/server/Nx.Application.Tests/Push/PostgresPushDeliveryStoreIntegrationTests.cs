// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Persistence.Push;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Identity.Push;
using Nx.Domain.Identifiers;
using Nx.Domain.Push;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence.Push;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Push;

[Trait("Category", "Integration")]
public sealed class PostgresPushDeliveryStoreIntegrationTests : IAsyncLifetime
{
    // NX_TEST_POSTGRES_ADMIN_CONNECTION (existing server instead of a container) is honoured by PostgresTestCluster.
    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresPushDeliveryStore? _store;
    private string _runtimeConnectionString = string.Empty;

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
        _runtimeConnectionString = runtimeBuilder.ConnectionString;
        _runtimeDataSource = PostgresDataSourceFactory.Create(_runtimeConnectionString);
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
    public async Task AbandonedClaim_IsReleasedAndClaimedInTheSamePass_ByOneWorkerOnly()
    {
        (OrganizationId organization, MemberId member, RoomId room) = await this.SeedOrganizationAsync("samepass").ConfigureAwait(true);
        Guid row = await this.InsertOutboxAsync(organization, member, room, seq: 1).ConfigureAwait(true);
        _ = await _store!.ClaimPushJobsAsync(organization, 10).ConfigureAwait(true);
        TimeSpan lease = TimeSpan.FromMinutes(5);
        TimeSpan never = TimeSpan.FromDays(1);

        for (int round = 0; round < 3; round++)
        {
            await this.ExecAsync($"UPDATE notification_outbox SET claimed_at = now() - interval '1 hour' WHERE id = '{row}';").ConfigureAwait(true);

            PushClaim[] claims = await Task.WhenAll(
                _store!.ClaimPushJobsAsync(organization, lease, never, 10),
                _store!.ClaimPushJobsAsync(organization, lease, never, 10)).ConfigureAwait(true);

            Assert.Equal(row, Assert.Single(claims.SelectMany(static claim => claim.Jobs)).Entry.Id);
            Assert.Equal(1, claims.Sum(static claim => claim.Recovery.Released));
        }
    }

    [Fact]
    public async Task RowPastItsMaximumAge_IsExpiredBeforeTheClaimOfTheSamePass_AndNeverHandedOut()
    {
        (OrganizationId organization, MemberId member, RoomId room) = await this.SeedOrganizationAsync("expirefirst").ConfigureAwait(true);
        Guid old = await this.InsertOutboxAsync(organization, member, room, seq: 1).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE notification_outbox SET due_at = now() - interval '2 hours' WHERE id = '{old}';").ConfigureAwait(true);
        Guid fresh = await this.InsertOutboxAsync(organization, member, room, seq: 2).ConfigureAwait(true);

        PushClaim claim = await _store!.ClaimPushJobsAsync(organization, TimeSpan.FromMinutes(5), TimeSpan.FromHours(1), 10).ConfigureAwait(true);

        Assert.Equal(fresh, Assert.Single(claim.Jobs).Entry.Id);
        Assert.Equal(1, claim.Recovery.Expired);
        Assert.Equal(1, await this.ScalarAsync<long>(
            $"SELECT count(*) FROM notification_outbox WHERE id = '{old}' AND state = {(short)PushDeliveryState.Failed} AND last_error = 'expired';").ConfigureAwait(true));
    }

    /// <summary>
    /// An idle pass is one round trip for the pinned batch and one for the commit; a pass that claims adds one for the devices.
    /// </summary>
    [Fact]
    public async Task Claim_TakesTwoRoundTripsWhenIdle_AndThreeWithAJob()
    {
        (OrganizationId organization, MemberId member, RoomId room) = await this.SeedOrganizationAsync("roundtrips").ConfigureAwait(true);
        NpgsqlConnectionStringBuilder relayed = new(_runtimeConnectionString);
        PgTurnCountingRelay relay = new(relayed.Host!, relayed.Port);
        await using (relay.ConfigureAwait(true))
        {
            relay.Start();
            relayed.Host = "127.0.0.1";
            relayed.Port = relay.Port;
            relayed.SslMode = SslMode.Disable;
            relayed.MaxPoolSize = 1;
            relayed.MinPoolSize = 1;
            using NpgsqlDataSource data = PostgresDataSourceFactory.Create(relayed.ConnectionString);
            PostgresPushDeliveryStore store = new(data);
            _ = await store.ClaimPushJobsAsync(organization, 10).ConfigureAwait(true);

            relay.Reset();
            Assert.Empty(await store.ClaimPushJobsAsync(organization, 10).ConfigureAwait(true));
            Assert.Equal(2, relay.Turns);

            _ = await this.InsertOutboxAsync(organization, member, room, seq: 1).ConfigureAwait(true);
            relay.Reset();
            _ = Assert.Single(await store.ClaimPushJobsAsync(organization, 10).ConfigureAwait(true));
            Assert.Equal(3, relay.Turns);
        }
    }

    [Fact]
    public async Task UpsertDevice_EveryProviderAndPlatform_IsWrittenAsItsNumberAndReadBack()
    {
        (OrganizationId organization, MemberId member, _) = await this.SeedOrganizationAsync("push-numbers").ConfigureAwait(true);

        foreach (PushProvider provider in Enum.GetValues<PushProvider>())
        {
            foreach (PushPlatform platform in Enum.GetValues<PushPlatform>())
            {
                // The store pairs no provider with a platform; only a WNS token has to be a channel address.
                string token = $"https://db5.notify.windows.com/?token={provider}-{platform}";
                PushDeviceRecord device = await _store!.UpsertDeviceAsync(NewDevice(organization, member, provider, platform, token)).ConfigureAwait(true);

                Assert.Equal((provider, platform), (device.Provider, device.Platform));
                Assert.Equal(
                    $"{(int)provider}/{(int)platform}",
                    await this.ScalarAsync<string>($"SELECT provider || '/' || platform FROM push_device WHERE id = '{device.Id}';").ConfigureAwait(true));
            }
        }
    }

    [Theory]
    [InlineData(257)]
    [InlineData(-255)]
    public async Task ClaimPushJobs_ADeviceNumberThatDoesNotFitTheEnum_IsNoMember(short stored)
    {
        (OrganizationId organization, MemberId member, RoomId room) = await this.SeedOrganizationAsync("no-member").ConfigureAwait(true);
        Guid session = await this.InsertSessionAsync(organization, member).ConfigureAwait(true);
        PushDeviceRecord device = await _store!.UpsertDeviceAsync(NewDevice(organization, member, PushProvider.Fcm, PushPlatform.Android, "out-of-range") with { DeviceSessionId = session }).ConfigureAwait(true);
        // Only a write from outside the store can hold such a number; its low byte here is 1, which is a member of both enums.
        await this.ExecAsync($"UPDATE push_device SET provider = {stored}, platform = {stored} WHERE id = '{device.Id}';").ConfigureAwait(true);
        _ = await this.InsertOutboxAsync(organization, member, room, seq: 1).ConfigureAwait(true);

        PushJob job = Assert.Single(await _store.ClaimPushJobsAsync(organization, 10).ConfigureAwait(true));

        PushDeviceRecord read = Assert.Single(job.Devices);
        Assert.Equal(((PushProvider)0, (PushPlatform)0), (read.Provider, read.Platform));
    }

    [Fact]
    public async Task ClaimPushJobs_TwoConcurrentClaimers_AreDisjoint()
    {
        (OrganizationId organization, MemberId member, RoomId room) = await this.SeedOrganizationAsync("claim").ConfigureAwait(true);
        List<Guid> seeded = [];
        for (int i = 1; i <= 20; i++)
        {
            seeded.Add(await this.InsertOutboxAsync(organization, member, room, seq: i).ConfigureAwait(true));
        }

        Task<IReadOnlyList<PushJob>> a = _store!.ClaimPushJobsAsync(organization, 12);
        Task<IReadOnlyList<PushJob>> b = _store!.ClaimPushJobsAsync(organization, 12);
        IReadOnlyList<PushJob>[] claimed = await Task.WhenAll(a, b).ConfigureAwait(true);

        HashSet<Guid> first = [.. claimed[0].Select(static j => j.Entry.Id)];
        HashSet<Guid> second = [.. claimed[1].Select(static j => j.Entry.Id)];
        Assert.Empty(first.Intersect(second));
        Assert.Equal(20, first.Count + second.Count);
        Assert.Equal(seeded.Order(), first.Union(second).Order());
        Assert.All(claimed.SelectMany(static c => c), static j => Assert.Equal(1, j.Entry.Attempts));
        Assert.Equal(0, await this.ScalarAsync<long>($"SELECT count(*) FROM notification_outbox WHERE organization_id = '{organization.Value}' AND state = 1;").ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimPushJobs_LeavesOutADeletedRoomAndARoomTheMemberIsNotIn_WithoutUsingUpTheLimit()
    {
        (OrganizationId organization, MemberId member, RoomId live) = await this.SeedOrganizationAsync("gone-a").ConfigureAwait(true);
        (OrganizationId other, MemberId otherMember, RoomId otherLive) = await this.SeedOrganizationAsync("gone-b").ConfigureAwait(true);
        MemberId colleague = await this.InsertMemberAsync(organization).ConfigureAwait(true);
        RoomId deleted = await this.InsertRoomAsync(organization, deleted: true, member, colleague).ConfigureAwait(true);
        // Somebody else is still in it: only this member's own row decides.
        RoomId left = await this.InsertRoomAsync(organization, deleted: false, colleague).ConfigureAwait(true);

        // The rows that are left out are due first, so that they would fill the limit.
        Guid ofDeleted = await this.InsertOutboxAsync(organization, member, deleted, seq: 1).ConfigureAwait(true);
        Guid ofLeft = await this.InsertOutboxAsync(organization, member, left, seq: 1).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE notification_outbox SET due_at = now() - interval '1 hour' WHERE organization_id = '{organization.Value}';").ConfigureAwait(true);
        Guid ofLive = await this.InsertOutboxAsync(organization, member, live, seq: 1).ConfigureAwait(true);
        Guid announced = await this.InsertAnnouncementOutboxAsync(organization, member).ConfigureAwait(true);
        Guid elsewhere = await this.InsertOutboxAsync(other, otherMember, otherLive, seq: 1).ConfigureAwait(true);

        IReadOnlyList<PushJob> claimed = await _store!.ClaimPushJobsAsync(organization, 2).ConfigureAwait(true);

        Assert.Equal(new[] { ofLive, announced }.Order(), claimed.Select(static j => j.Entry.Id).Order());
        Assert.Equal(1, await this.StateAsync(organization, ofDeleted).ConfigureAwait(true));
        Assert.Equal(1, await this.StateAsync(organization, ofLeft).ConfigureAwait(true));
        Assert.Equal(1, await this.StateAsync(other, elsewhere).ConfigureAwait(true));
        Assert.Equal(elsewhere, Assert.Single(await _store!.ClaimPushJobsAsync(other, 100).ConfigureAwait(true)).Entry.Id);

        // What is left out ends by the sweep that ends every row nobody claims.
        Assert.Equal(2, (await _store!.RecoverPushJobsAsync(organization, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30)).ConfigureAwait(true)).Expired);
        Assert.Equal(
            2,
            await this.ScalarAsync<long>($"SELECT count(*) FROM notification_outbox WHERE id IN ('{ofDeleted}', '{ofLeft}') AND state = 4 AND last_error = 'expired';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimPushJobs_WithALongBacklog_ReadsRoomsAndMembershipsByKey()
    {
        (OrganizationId organization, MemberId member, _) = await this.SeedOrganizationAsync("plan").ConfigureAwait(true);
        // Without OFFSET 0 the planner hashes both tables already at this size; keep the seed small, the whole insert is one command.
        await this.ExecAsync(
            $"""
            INSERT INTO member (organization_id, id, display_name, organization_role, status)
            SELECT '{organization.Value}', md5('m' || g)::uuid, 'x', 1, 1 FROM generate_series(1, 200) g;
            INSERT INTO room (organization_id, id, kind, name, created_by)
            SELECT '{organization.Value}', md5('r' || g)::uuid, 3, 'r', '{member.Value}' FROM generate_series(1, 500) g;
            INSERT INTO room_member (organization_id, room_id, member_id)
            SELECT '{organization.Value}', md5('r' || r)::uuid, md5('m' || ((r + i) % 200 + 1))::uuid FROM generate_series(1, 500) r, generate_series(1, 10) i;
            INSERT INTO notification_outbox (organization_id, id, member_id, room_id, seq, reason, due_at)
            SELECT '{organization.Value}', gen_random_uuid(), '{member.Value}', md5('r' || (g % 500 + 1))::uuid, g, 1, now() - interval '1 minute' FROM generate_series(1, 2000) g;
            ANALYZE room;
            ANALYZE room_member;
            ANALYZE notification_outbox;
            """).ConfigureAwait(true);

        List<string> lines = [];
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand explain = new("EXPLAIN (COSTS OFF) " + PushSql.ClaimPushJobs.TrimEnd().TrimEnd(';'), conn);
            _ = explain.Parameters.AddWithValue(organization.Value);
            _ = explain.Parameters.AddWithValue(DateTimeOffset.UtcNow);
            _ = explain.Parameters.AddWithValue(100);
            NpgsqlDataReader reader = await explain.ExecuteReaderAsync().ConfigureAwait(true);
            await using (reader.ConfigureAwait(true))
            {
                while (await reader.ReadAsync().ConfigureAwait(true))
                {
                    lines.Add(reader.GetString(0));
                }
            }
        }

        string plan = string.Join('\n', lines);
        // Only a read made for one outbox row can name that row: a table read once and hashed cannot.
        Assert.Contains("(id = p.room_id)", plan, StringComparison.Ordinal);
        Assert.Contains("(member_id = p.member_id)", plan, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InsertManyOutboxRows_EmitsOneNxPushPerOrganization_WithTheOrganizationIdOnly()
    {
        (OrganizationId organizationA, MemberId memberA, RoomId roomA) = await this.SeedOrganizationAsync("notify-a").ConfigureAwait(true);
        (OrganizationId organizationB, MemberId memberB, RoomId roomB) = await this.SeedOrganizationAsync("notify-b").ConfigureAwait(true);
        const string Marker = "end-of-inserts";

        NpgsqlConnection listener = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (listener.ConfigureAwait(true))
        {
            List<string> payloads = [];
            listener.Notification += (_, e) => payloads.Add(e.Payload);
            using (NpgsqlCommand listen = new("LISTEN nx_push;", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            await this.ExecAsync(OutboxInsert([(organizationA, memberA, roomA)], rows: 50)).ConfigureAwait(true);
            await this.ExecAsync(OutboxInsert([(organizationA, memberA, roomA), (organizationB, memberB, roomB)], rows: 50)).ConfigureAwait(true);

            // Notifications arrive in commit order, so everything before the marker is all the inserts sent.
            await this.ExecAsync($"SELECT pg_notify('nx_push', '{Marker}');").ConfigureAwait(true);
            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(30));
            while (!payloads.Contains(Marker))
            {
                await listener.WaitAsync(cts.Token).ConfigureAwait(true);
            }

            string a = organizationA.Value.ToString("D");
            string b = organizationB.Value.ToString("D");
            Assert.Equal(4, payloads.Count);
            Assert.Equal(a, payloads[0]);
            Assert.Equal(new[] { a, b }.Order(), payloads.GetRange(1, 2).Order());
            Assert.Equal(Marker, payloads[3]);
        }
    }

    [Fact]
    public async Task OtherOrganization_CannotSeeDevicesOrJobs()
    {
        (OrganizationId organizationA, MemberId memberA, RoomId roomA) = await this.SeedOrganizationAsync("iso-a").ConfigureAwait(true);
        (OrganizationId organizationB, _, _) = await this.SeedOrganizationAsync("iso-b").ConfigureAwait(true);

        Guid session = await this.InsertSessionAsync(organizationA, memberA).ConfigureAwait(true);
        PushDeviceRecord device = await _store!.UpsertDeviceAsync(NewDevice(organizationA, memberA, PushProvider.Fcm, PushPlatform.Android, "tok-a") with { DeviceSessionId = session }).ConfigureAwait(true);
        Guid jobId = await this.InsertOutboxAsync(organizationA, memberA, roomA, seq: 1).ConfigureAwait(true);

        Assert.Empty(await this.ActiveDevicesAsync(organizationB, memberA).ConfigureAwait(true));
        Assert.Empty(await _store.ClaimPushJobsAsync(organizationB, 100).ConfigureAwait(true));

        await _store.RecordPushOutcomesAsync(organizationB, [new PushJobOutcome { OutboxId = jobId, State = PushDeliveryState.Sent, FailureCode = string.Empty, InvalidatedDeviceIds = [device.Id] }]).ConfigureAwait(true);

        _ = Assert.Single(await this.ActiveDevicesAsync(organizationA, memberA).ConfigureAwait(true));
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM notification_outbox WHERE organization_id = '{organizationA.Value}' AND id = '{jobId}' AND state = 1;").ConfigureAwait(true));

        IReadOnlyList<PushJob> claimed = await _store.ClaimPushJobsAsync(organizationA, 100).ConfigureAwait(true);
        PushJob job = Assert.Single(claimed);
        Assert.Equal(device.Id, Assert.Single(job.Devices).Id);
    }

    [Fact]
    public async Task RecordPushOutcomes_MixedBatch_UpdatesOnlySendingRowsOfThatOrganization()
    {
        (OrganizationId organization, MemberId member, RoomId room) = await this.SeedOrganizationAsync("mixa").ConfigureAwait(true);
        (OrganizationId other, MemberId otherMember, RoomId otherRoom) = await this.SeedOrganizationAsync("mixb").ConfigureAwait(true);
        PushDeviceRecord device = await _store!.UpsertDeviceAsync(NewDevice(organization, member, PushProvider.Fcm, PushPlatform.Android, "mix-tok")).ConfigureAwait(true);
        Guid retry = await this.InsertOutboxAsync(organization, member, room, seq: 1).ConfigureAwait(true);
        Guid sentId = await this.InsertOutboxAsync(organization, member, room, seq: 2).ConfigureAwait(true);
        Guid failed = await this.InsertOutboxAsync(organization, member, room, seq: 3).ConfigureAwait(true);
        Guid noDevice = await this.InsertOutboxAsync(organization, member, room, seq: 4).ConfigureAwait(true);
        _ = await _store.ClaimPushJobsAsync(organization, 100).ConfigureAwait(true);
        Guid notSending = await this.InsertOutboxAsync(organization, member, room, seq: 5).ConfigureAwait(true);
        Guid otherRow = await this.InsertOutboxAsync(other, otherMember, otherRoom, seq: 1).ConfigureAwait(true);
        _ = await _store.ClaimPushJobsAsync(other, 100).ConfigureAwait(true);

        DateTimeOffset later = DateTimeOffset.UtcNow.AddHours(1);
        PushJobOutcome[] outcomes =
        [
            new PushJobOutcome { OutboxId = retry, State = PushDeliveryState.Pending, FailureCode = "retry", DueAt = later, InvalidatedDeviceIds = [device.Id] },
            new PushJobOutcome { OutboxId = sentId, State = PushDeliveryState.Sent, FailureCode = string.Empty },
            new PushJobOutcome { OutboxId = failed, State = PushDeliveryState.Failed, FailureCode = "rejected" },
            new PushJobOutcome { OutboxId = noDevice, State = PushDeliveryState.NoDevice, FailureCode = "no_device" },
            new PushJobOutcome { OutboxId = notSending, State = PushDeliveryState.Sent, FailureCode = string.Empty },
        ];

        // The same ids under another organization change nothing.
        await _store.RecordPushOutcomesAsync(other, outcomes).ConfigureAwait(true);
        Assert.Equal(2, await this.StateAsync(organization, retry).ConfigureAwait(true));
        Assert.Equal(2, await this.StateAsync(organization, sentId).ConfigureAwait(true));
        Assert.Equal(0, await this.ScalarAsync<long>($"SELECT count(*) FROM push_device WHERE id = '{device.Id}' AND invalidated_at IS NOT NULL;").ConfigureAwait(true));

        await _store.RecordPushOutcomesAsync(organization, outcomes).ConfigureAwait(true);

        Assert.Equal(1, await this.StateAsync(organization, retry).ConfigureAwait(true));
        Assert.Equal(3, await this.StateAsync(organization, sentId).ConfigureAwait(true));
        Assert.Equal(4, await this.StateAsync(organization, failed).ConfigureAwait(true));
        Assert.Equal(5, await this.StateAsync(organization, noDevice).ConfigureAwait(true));
        Assert.Equal(1, await this.StateAsync(organization, notSending).ConfigureAwait(true));
        Assert.Equal(2, await this.StateAsync(other, otherRow).ConfigureAwait(true));
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM push_device WHERE id = '{device.Id}' AND invalidated_at IS NOT NULL;").ConfigureAwait(true));
    }

    [Fact]
    public async Task RecordPushOutcomes_EmptyList_IsNoOp_AndPendingWithoutDueAt_Throws()
    {
        (OrganizationId organization, _, _) = await this.SeedOrganizationAsync("emp").ConfigureAwait(true);

        await _store!.RecordPushOutcomesAsync(organization, []).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<ArgumentException>(
            () => _store.RecordPushOutcomesAsync(organization, [new PushJobOutcome { OutboxId = Guid.NewGuid(), State = PushDeliveryState.Pending, FailureCode = "retry" }])).ConfigureAwait(true);
    }

    [Fact]
    public async Task UpsertDevice_DuplicateProviderToken_KeepsOneRow()
    {
        (OrganizationId organization, MemberId member, _) = await this.SeedOrganizationAsync("dup").ConfigureAwait(true);

        PushDeviceRecord first = await _store!.UpsertDeviceAsync(NewDevice(organization, member, PushProvider.Fcm, PushPlatform.Android, "same-token")).ConfigureAwait(true);
        await _store.RecordPushOutcomesAsync(organization, [InvalidateOnly(first.Id)]).ConfigureAwait(true);
        PushDeviceRecord second = await _store.UpsertDeviceAsync(NewDevice(organization, member, PushProvider.Fcm, PushPlatform.Android, "same-token") with { Locale = "en-US" }).ConfigureAwait(true);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM push_device WHERE id = '{second.Id}' AND invalidated_at IS NULL;").ConfigureAwait(true));
        Assert.Equal("en-US", second.Locale);
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM push_device WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));

        PushDeviceRecord otherProvider = await _store.UpsertDeviceAsync(NewDevice(organization, member, PushProvider.Apns, PushPlatform.MacOs, "same-token")).ConfigureAwait(true);
        Assert.NotEqual(first.Id, otherProvider.Id);
    }

    [Theory]
    [InlineData("https://evil.example.com/x")]
    [InlineData("http://db5.notify.windows.com/x")]
    [InlineData("https://notify.windows.com.evil.example.com/x")]
    public async Task UpsertDevice_NonWindowsWnsChannel_IsRejected(string channel)
    {
        (OrganizationId organization, MemberId member, _) = await this.SeedOrganizationAsync("wns").ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ArgumentException>(
            () => _store!.UpsertDeviceAsync(NewDevice(organization, member, PushProvider.Wns, PushPlatform.Windows, channel))).ConfigureAwait(true);

        Assert.Equal(0, await this.ScalarAsync<long>($"SELECT count(*) FROM push_device WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));

        PushDeviceRecord ok = await _store!.UpsertDeviceAsync(NewDevice(organization, member, PushProvider.Wns, PushPlatform.Windows, "https://db5.notify.windows.com/?token=abc")).ConfigureAwait(true);
        Assert.Equal(PushProvider.Wns, ok.Provider);
    }

    [Fact]
    public async Task JobLifecycle_RetrySentFailedNoDevice_AndStaleClaimRelease()
    {
        (OrganizationId organization, MemberId member, RoomId room) = await this.SeedOrganizationAsync("life").ConfigureAwait(true);
        Guid a = await this.InsertOutboxAsync(organization, member, room, seq: 1).ConfigureAwait(true);
        Guid b = await this.InsertOutboxAsync(organization, member, room, seq: 2).ConfigureAwait(true);
        Guid c = await this.InsertOutboxAsync(organization, member, room, seq: 3).ConfigureAwait(true);

        IReadOnlyList<PushJob> claimed = await _store!.ClaimPushJobsAsync(organization, 100).ConfigureAwait(true);
        Assert.Equal(3, claimed.Count);
        Assert.All(claimed, static j => Assert.Empty(j.Devices));

        DateTimeOffset later = DateTimeOffset.UtcNow.AddHours(1);
        await _store!.RecordPushOutcomesAsync(
            organization,
            [
                new PushJobOutcome { OutboxId = a, State = PushDeliveryState.Pending, FailureCode = "retry", DueAt = later },
                new PushJobOutcome { OutboxId = b, State = PushDeliveryState.Sent, FailureCode = string.Empty },
                new PushJobOutcome { OutboxId = c, State = PushDeliveryState.NoDevice, FailureCode = "provider_disabled" },
            ]).ConfigureAwait(true);

        Assert.Equal(1, await this.StateAsync(organization, a).ConfigureAwait(true));
        Assert.Equal(3, await this.StateAsync(organization, b).ConfigureAwait(true));
        Assert.Equal(5, await this.StateAsync(organization, c).ConfigureAwait(true));
        Assert.Empty(await _store.ClaimPushJobsAsync(organization, 100).ConfigureAwait(true));

        await this.ExecAsync($"UPDATE notification_outbox SET due_at = now() - interval '1 second' WHERE organization_id = '{organization.Value}' AND id = '{a}';").ConfigureAwait(true);
        PushJob again = Assert.Single(await _store.ClaimPushJobsAsync(organization, 100).ConfigureAwait(true));
        Assert.Equal(2, again.Entry.Attempts);

        await _store.RecordPushOutcomesAsync(organization, [new PushJobOutcome { OutboxId = a, State = PushDeliveryState.Failed, FailureCode = "retries_exhausted" }]).ConfigureAwait(true);
        Assert.Equal(4, await this.StateAsync(organization, a).ConfigureAwait(true));

        Guid d = await this.InsertOutboxAsync(organization, member, room, seq: 4).ConfigureAwait(true);
        _ = await _store.ClaimPushJobsAsync(organization, 100).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE notification_outbox SET claimed_at = now() - interval '1 hour' WHERE organization_id = '{organization.Value}' AND id = '{d}';").ConfigureAwait(true);
        Assert.Equal(1, (await _store.RecoverPushJobsAsync(organization, TimeSpan.FromMinutes(5), TimeSpan.FromHours(1)).ConfigureAwait(true)).Released);
        Assert.Equal(1, await this.StateAsync(organization, d).ConfigureAwait(true));

        Guid e = await this.InsertOutboxAsync(organization, member, room, seq: 5).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE notification_outbox SET state = 2, attempts = 5, claimed_at = now() - interval '1 hour' WHERE organization_id = '{organization.Value}' AND id = '{e}';").ConfigureAwait(true);
        _ = await _store.RecoverPushJobsAsync(organization, TimeSpan.FromMinutes(5), TimeSpan.FromHours(1)).ConfigureAwait(true);
        Assert.Equal(4, await this.StateAsync(organization, e).ConfigureAwait(true));
    }

    [Fact]
    public async Task InvalidateDevicesForSession_TouchesOnlyThatSessionAndOrganization()
    {
        (OrganizationId organizationA, MemberId memberA, _) = await this.SeedOrganizationAsync("sessa").ConfigureAwait(true);
        (OrganizationId organizationB, MemberId memberB, _) = await this.SeedOrganizationAsync("sessb").ConfigureAwait(true);
        Guid sessionOne = Guid.CreateVersion7();
        Guid sessionTwo = Guid.CreateVersion7();

        PushDeviceRecord inSession = await _store!.UpsertDeviceAsync(NewDevice(organizationA, memberA, PushProvider.Fcm, PushPlatform.Android, "s1") with { DeviceSessionId = sessionOne }).ConfigureAwait(true);
        PushDeviceRecord otherSession = await _store.UpsertDeviceAsync(NewDevice(organizationA, memberA, PushProvider.Fcm, PushPlatform.Android, "s2") with { DeviceSessionId = sessionTwo }).ConfigureAwait(true);
        PushDeviceRecord otherOrganization = await _store.UpsertDeviceAsync(NewDevice(organizationB, memberB, PushProvider.Fcm, PushPlatform.Android, "s3") with { DeviceSessionId = sessionOne }).ConfigureAwait(true);

        Assert.Equal(1, await _store.InvalidateDevicesForSessionAsync(organizationA, sessionOne).ConfigureAwait(true));

        IReadOnlyList<(Guid Id, string Token)> activeA = await this.ActiveDevicesAsync(organizationA, memberA).ConfigureAwait(true);
        Assert.Equal(otherSession.Id, Assert.Single(activeA).Id);
        _ = Assert.Single(await this.ActiveDevicesAsync(organizationB, memberB).ConfigureAwait(true));
        Assert.Equal(otherOrganization.Id, (await this.ActiveDevicesAsync(organizationB, memberB).ConfigureAwait(true))[0].Id);

        // Invalidated, never deleted.
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM push_device WHERE organization_id = '{organizationA.Value}' AND id = '{inSession.Id}' AND invalidated_at IS NOT NULL;").ConfigureAwait(true));
    }

    [Fact]
    public async Task InvalidateDevicesForSessions_TouchesOnlyListedSessionsOfThatOrganization()
    {
        (OrganizationId organizationA, MemberId memberA, _) = await this.SeedOrganizationAsync("batcha").ConfigureAwait(true);
        (OrganizationId organizationB, MemberId memberB, _) = await this.SeedOrganizationAsync("batchb").ConfigureAwait(true);
        Guid sessionOne = Guid.CreateVersion7();
        Guid sessionTwo = Guid.CreateVersion7();
        Guid sessionThree = Guid.CreateVersion7();

        PushDeviceRecord listedOne = await _store!.UpsertDeviceAsync(NewDevice(organizationA, memberA, PushProvider.Fcm, PushPlatform.Android, "b1") with { DeviceSessionId = sessionOne }).ConfigureAwait(true);
        PushDeviceRecord listedTwo = await _store.UpsertDeviceAsync(NewDevice(organizationA, memberA, PushProvider.Fcm, PushPlatform.Android, "b2") with { DeviceSessionId = sessionTwo }).ConfigureAwait(true);
        PushDeviceRecord unlisted = await _store.UpsertDeviceAsync(NewDevice(organizationA, memberA, PushProvider.Fcm, PushPlatform.Android, "b3") with { DeviceSessionId = sessionThree }).ConfigureAwait(true);
        PushDeviceRecord otherOrganization = await _store.UpsertDeviceAsync(NewDevice(organizationB, memberB, PushProvider.Fcm, PushPlatform.Android, "b4") with { DeviceSessionId = sessionOne }).ConfigureAwait(true);

        Assert.Equal(2, await _store.InvalidateDevicesForSessionsAsync(organizationA, [new DeviceSessionId(sessionOne), new DeviceSessionId(sessionTwo)]).ConfigureAwait(true));

        IReadOnlyList<(Guid Id, string Token)> activeA = await this.ActiveDevicesAsync(organizationA, memberA).ConfigureAwait(true);
        Assert.Equal(unlisted.Id, Assert.Single(activeA).Id);
        IReadOnlyList<(Guid Id, string Token)> activeB = await this.ActiveDevicesAsync(organizationB, memberB).ConfigureAwait(true);
        Assert.Equal(otherOrganization.Id, Assert.Single(activeB).Id);

        // Invalidated, never deleted.
        Assert.Equal(2, await this.ScalarAsync<long>($"SELECT count(*) FROM push_device WHERE organization_id = '{organizationA.Value}' AND id IN ('{listedOne.Id}', '{listedTwo.Id}') AND invalidated_at IS NOT NULL;").ConfigureAwait(true));
        Assert.Equal(0, await _store.InvalidateDevicesForSessionsAsync(organizationA, []).ConfigureAwait(true));
    }

    [Fact]
    public async Task InvalidateOwnedDevice_RequiresOwnerAndOrganization()
    {
        (OrganizationId organization, MemberId owner, _) = await this.SeedOrganizationAsync("own").ConfigureAwait(true);
        (OrganizationId otherOrganization, _, _) = await this.SeedOrganizationAsync("own2").ConfigureAwait(true);
        MemberId stranger = MemberId.NewVersion7();
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{organization.Value}', '{stranger.Value}', 'Other', 1, 1);").ConfigureAwait(true);
        PushDeviceRecord device = await _store!.UpsertDeviceAsync(NewDevice(organization, owner, PushProvider.Fcm, PushPlatform.Android, "own-token")).ConfigureAwait(true);

        Assert.False(await _store.InvalidateOwnedDeviceAsync(organization, stranger, device.Id).ConfigureAwait(true));
        Assert.False(await _store.InvalidateOwnedDeviceAsync(otherOrganization, owner, device.Id).ConfigureAwait(true));
        _ = Assert.Single(await this.ActiveDevicesAsync(organization, owner).ConfigureAwait(true));

        Assert.True(await _store.InvalidateOwnedDeviceAsync(organization, owner, device.Id).ConfigureAwait(true));
        Assert.Empty(await this.ActiveDevicesAsync(organization, owner).ConfigureAwait(true));
    }

    [Fact]
    public async Task TrimActiveDevices_KeepsNewestAndMemberInvalidationIsScoped()
    {
        (OrganizationId organization, MemberId member, _) = await this.SeedOrganizationAsync("trim").ConfigureAwait(true);
        (OrganizationId otherOrganization, MemberId otherMember, _) = await this.SeedOrganizationAsync("trim2").ConfigureAwait(true);
        FakeTimeProvider time = new(DateTimeOffset.UtcNow);
        PostgresPushDeliveryStore clocked = new(_runtimeDataSource!, time);
        for (int i = 0; i < 5; i++)
        {
            _ = await clocked.UpsertDeviceAsync(NewDevice(organization, member, PushProvider.Fcm, PushPlatform.Android, $"t{i}")).ConfigureAwait(true);
            time.Advance(TimeSpan.FromSeconds(1));
        }

        _ = await _store!.UpsertDeviceAsync(NewDevice(otherOrganization, otherMember, PushProvider.Fcm, PushPlatform.Android, "t0")).ConfigureAwait(true);

        Assert.Equal(2, await _store.TrimActiveDevicesAsync(organization, member, 3).ConfigureAwait(true));
        IReadOnlyList<(Guid Id, string Token)> active = await this.ActiveDevicesAsync(organization, member).ConfigureAwait(true);
        Assert.Equal(["t2", "t3", "t4"], [.. active.Select(d => d.Token).Order()]);

        Assert.Equal(3, await _store.InvalidateDevicesForMemberAsync(organization, member).ConfigureAwait(true));
        Assert.Empty(await this.ActiveDevicesAsync(organization, member).ConfigureAwait(true));
        _ = Assert.Single(await this.ActiveDevicesAsync(otherOrganization, otherMember).ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimPushJobs_ReturnsOnlyDevicesOfALiveSessionOfThatMemberAndOrganization()
    {
        (OrganizationId organization, MemberId member, RoomId room) = await this.SeedOrganizationAsync("live-a").ConfigureAwait(true);
        (OrganizationId other, MemberId otherOrganizationMember, _) = await this.SeedOrganizationAsync("live-b").ConfigureAwait(true);
        MemberId colleague = await this.InsertMemberAsync(organization).ConfigureAwait(true);

        // Whole seconds, so that "expires exactly now" survives the microsecond precision of timestamptz; a minute ahead, so that
        // the outbox row written below is already due on this clock.
        DateTimeOffset now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 60);
        PostgresPushDeliveryStore clocked = new(_runtimeDataSource!, new FakeTimeProvider(now));

        Guid active = await this.InsertSessionAsync(organization, member).ConfigureAwait(true);
        Guid almostIdle = await this.InsertSessionAsync(organization, member, idleExpiresAt: now.AddSeconds(1)).ConfigureAwait(true);
        Guid revoked = await this.InsertSessionAsync(organization, member, revokedAt: now.AddMinutes(-1)).ConfigureAwait(true);
        Guid idleExpired = await this.InsertSessionAsync(organization, member, idleExpiresAt: now).ConfigureAwait(true);
        Guid absolutelyExpired = await this.InsertSessionAsync(organization, member, absoluteExpiresAt: now).ConfigureAwait(true);
        Guid ofColleague = await this.InsertSessionAsync(organization, colleague).ConfigureAwait(true);
        Guid ofOtherOrganization = await this.InsertSessionAsync(other, otherOrganizationMember).ConfigureAwait(true);

        List<Guid> expected = [];
        foreach ((string token, Guid? session, bool delivered) in new (string, Guid?, bool)[]
        {
            ("active", active, true),
            ("almost-idle", almostIdle, true),
            ("revoked", revoked, false),
            ("idle-expired", idleExpired, false),
            ("absolutely-expired", absolutelyExpired, false),
            ("missing", Guid.CreateVersion7(), false),
            ("none", null, false),
            ("colleague", ofColleague, false),
            ("other-organization", ofOtherOrganization, false),
        })
        {
            PushDeviceRecord device = await clocked.UpsertDeviceAsync(NewDevice(organization, member, PushProvider.Fcm, PushPlatform.Android, token) with { DeviceSessionId = session }).ConfigureAwait(true);
            if (delivered)
            {
                expected.Add(device.Id);
            }
        }

        _ = await this.InsertOutboxAsync(organization, member, room, seq: 1).ConfigureAwait(true);

        PushJob job = Assert.Single(await clocked.ClaimPushJobsAsync(organization, 100).ConfigureAwait(true));

        Assert.Equal(expected.Order(), job.Devices.Select(static d => d.Id).Order());
    }

    [Fact]
    public async Task PurgeDeviceSessions_InvalidatesDevicesOfEndedSessionsOfThatOrganizationOnly()
    {
        (OrganizationId organization, MemberId member, _) = await this.SeedOrganizationAsync("sweep-a").ConfigureAwait(true);
        (OrganizationId other, MemberId otherMember, _) = await this.SeedOrganizationAsync("sweep-b").ConfigureAwait(true);
        // A minute ahead, so that the sweep sees the device rows written below as older than itself.
        DateTimeOffset now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 60);
        PostgresRetentionStore retention = new(_runtimeDataSource!, new FakeTimeProvider(now));

        Guid active = await this.InsertSessionAsync(organization, member).ConfigureAwait(true);
        Guid idleExpired = await this.InsertSessionAsync(organization, member, idleExpiresAt: now).ConfigureAwait(true);
        Guid revoked = await this.InsertSessionAsync(organization, member, revokedAt: now.AddMinutes(-1)).ConfigureAwait(true);
        Guid purged = await this.InsertSessionAsync(organization, member, absoluteExpiresAt: now.AddDays(-200)).ConfigureAwait(true);

        List<Guid> ids = [];
        foreach ((string token, Guid? session) in new (string, Guid?)[]
        {
            ("active", active),
            ("idle-expired", idleExpired),
            ("revoked", revoked),
            ("purged", purged),
            ("missing", Guid.CreateVersion7()),
        })
        {
            PushDeviceRecord device = await _store!.UpsertDeviceAsync(NewDevice(organization, member, PushProvider.Fcm, PushPlatform.Android, token) with { DeviceSessionId = session }).ConfigureAwait(true);
            ids.Add(device.Id);
        }

        PushDeviceRecord elsewhere = await _store!.UpsertDeviceAsync(NewDevice(other, otherMember, PushProvider.Fcm, PushPlatform.Android, "elsewhere") with { DeviceSessionId = Guid.CreateVersion7() }).ConfigureAwait(true);

        Assert.Equal(1, await retention.PurgeDeviceSessionsAsync(organization, now.AddDays(-180), 100).ConfigureAwait(true));

        Assert.Equal(ids[0], Assert.Single(await this.ActiveDevicesAsync(organization, member).ConfigureAwait(true)).Id);
        Assert.Equal(elsewhere.Id, Assert.Single(await this.ActiveDevicesAsync(other, otherMember).ConfigureAwait(true)).Id);
    }

    [Fact]
    public async Task PurgeDeviceSessions_KeepsADeviceThatANewSessionRegistersAgainWhileTheSweepRuns()
    {
        (OrganizationId organization, MemberId member, _) = await this.SeedOrganizationAsync("sweep-race").ConfigureAwait(true);
        Guid ended = await this.InsertSessionAsync(organization, member, idleExpiresAt: DateTimeOffset.UtcNow.AddMinutes(-1)).ConfigureAwait(true);

        // The blocker comes first both in insertion and in id order, so the sweep reaches it before the other row.
        PushDeviceRecord blocker = await _store!.UpsertDeviceAsync(NewDevice(organization, member, PushProvider.Fcm, PushPlatform.Android, "blocker") with { Id = new Guid("00000000-0000-7000-8000-000000000001"), DeviceSessionId = ended }).ConfigureAwait(true);
        PushDeviceRecord returning = await _store.UpsertDeviceAsync(NewDevice(organization, member, PushProvider.Fcm, PushPlatform.Android, "returning") with { Id = new Guid("00000000-0000-7000-8000-000000000002"), DeviceSessionId = ended }).ConfigureAwait(true);

        Task<int> sweep;
        NpgsqlConnection holder = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (transaction.ConfigureAwait(true))
            {
                using (NpgsqlCommand hold = new($"SELECT 1 FROM push_device WHERE id = '{blocker.Id}' FOR UPDATE;", holder, transaction))
                {
                    _ = await hold.ExecuteScalarAsync().ConfigureAwait(true);
                }

                sweep = new PostgresRetentionStore(_runtimeDataSource!).PurgeDeviceSessionsAsync(organization, DateTimeOffset.UtcNow.AddDays(-180), 100);
                using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
                while (await this.ScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND usename = 'nx_runtime';").ConfigureAwait(true) == 0)
                {
                    await Task.Delay(20, timeout.Token).ConfigureAwait(true);
                }

                Guid signedInAgain = await this.InsertSessionAsync(organization, member).ConfigureAwait(true);
                _ = await _store.UpsertDeviceAsync(NewDevice(organization, member, PushProvider.Fcm, PushPlatform.Android, "returning") with { DeviceSessionId = signedInAgain }).ConfigureAwait(true);
                await transaction.CommitAsync().ConfigureAwait(true);
            }
        }

        _ = await sweep.ConfigureAwait(true);

        // The blocker shows that the sweep did run over these rows.
        Assert.Equal(returning.Id, Assert.Single(await this.ActiveDevicesAsync(organization, member).ConfigureAwait(true)).Id);
    }

    private Task<IReadOnlyList<(Guid Id, string Token)>> ActiveDevicesAsync(OrganizationId organization, MemberId member)
        => TenantScopedReader.QueryAsync(
            _runtimeDataSource!,
            organization,
            "SELECT id, token FROM push_device WHERE member_id = $1 AND invalidated_at IS NULL ORDER BY created_at, id;",
            static r => (r.GetGuid(0), r.GetString(1)),
            member.Value);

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

    // A room of the organization with these members, deleted when asked for.
    private async Task<RoomId> InsertRoomAsync(OrganizationId organization, bool deleted, params MemberId[] members)
    {
        RoomId room = RoomId.NewVersion7();
        string archivedAt = deleted ? "now()" : "NULL";
        await this.ExecAsync(
            $"INSERT INTO room (organization_id, id, kind, name, created_by, archived_at) VALUES ('{organization.Value}', '{room.Value}', 3, 'room', '{members[0].Value}', {archivedAt});")
            .ConfigureAwait(false);
        foreach (MemberId member in members)
        {
            await this.ExecAsync($"INSERT INTO room_member (organization_id, room_id, member_id) VALUES ('{organization.Value}', '{room.Value}', '{member.Value}');").ConfigureAwait(false);
        }

        return room;
    }

    private async Task<Guid> InsertAnnouncementOutboxAsync(OrganizationId organization, MemberId member)
    {
        Guid announcement = Guid.CreateVersion7();
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO announcement (organization_id, id, author_member_id, title, body, level, starts_at, ends_at, created_at, updated_at)
            VALUES ('{organization.Value}', '{announcement}', '{member.Value}', 'T', 'B', 1, now(), now() + interval '1 day', now(), now());
            INSERT INTO notification_outbox (organization_id, id, member_id, announcement_id, reason, due_at)
            VALUES ('{organization.Value}', '{id}', '{member.Value}', '{announcement}', 6, now() - interval '1 second');
            """).ConfigureAwait(false);
        return id;
    }

    private async Task<MemberId> InsertMemberAsync(OrganizationId organization)
    {
        MemberId member = MemberId.NewVersion7();
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{organization.Value}', '{member.Value}', 'Other', 1, 1);").ConfigureAwait(false);
        return member;
    }

    private async Task<Guid> InsertSessionAsync(
        OrganizationId organization,
        MemberId member,
        DateTimeOffset? idleExpiresAt = null,
        DateTimeOffset? absoluteExpiresAt = null,
        DateTimeOffset? revokedAt = null)
    {
        Guid id = Guid.CreateVersion7();
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(
                "INSERT INTO device_session (organization_id, id, member_id, device_id, device_name, token_hash, idle_expires_at, absolute_expires_at, revoked_at) VALUES ($1, $2, $3, gen_random_uuid(), 'Phone', '\\x00', $4, $5, $6);",
                conn);
            _ = cmd.Parameters.AddWithValue(organization.Value);
            _ = cmd.Parameters.AddWithValue(id);
            _ = cmd.Parameters.AddWithValue(member.Value);
            _ = cmd.Parameters.AddWithValue(idleExpiresAt ?? DateTimeOffset.UtcNow.AddDays(30));
            _ = cmd.Parameters.AddWithValue(absoluteExpiresAt ?? DateTimeOffset.UtcNow.AddDays(90));
            _ = cmd.Parameters.AddWithValue(revokedAt is { } at ? at : DBNull.Value);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        return id;
    }

    private async Task<Guid> InsertOutboxAsync(OrganizationId organization, MemberId member, RoomId room, long seq)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            $"INSERT INTO notification_outbox (organization_id, id, member_id, room_id, seq, reason, due_at) VALUES ('{organization.Value}', '{id}', '{member.Value}', '{room.Value}', {seq}, 1, now() - interval '1 second');")
            .ConfigureAwait(false);
        return id;
    }

    private static string OutboxInsert(IReadOnlyList<(OrganizationId Organization, MemberId Member, RoomId Room)> targets, int rows)
    {
        IEnumerable<string> values = targets.SelectMany(t => Enumerable.Range(1, rows).Select(
            seq => $"('{t.Organization.Value}', '{Guid.CreateVersion7()}', '{t.Member.Value}', '{t.Room.Value}', {seq}, 1, now())"));
        return $"INSERT INTO notification_outbox (organization_id, id, member_id, room_id, seq, reason, due_at) VALUES {string.Join(", ", values)};";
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
