// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;
using Nx.Domain.Push;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence.Push;
using Nx.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class PostgresPushDeliveryStoreIntegrationTests : IAsyncLifetime
{
    // Optional: point at an existing PostgreSQL (superuser) instead of starting a Testcontainers one.
    private const string ExternalConnectionVariable = "NX_TEST_POSTGRES_ADMIN_CONNECTION";

    private readonly PostgreSqlContainer? _postgres = Environment.GetEnvironmentVariable(ExternalConnectionVariable) is null
        ? new PostgreSqlBuilder().WithImage("postgres:17-alpine").Build()
        : null;

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresPushDeliveryStore? _store;

    public async Task InitializeAsync()
    {
        string adminConnStr;
        if (_postgres is not null)
        {
            await _postgres.StartAsync().ConfigureAwait(false);
            adminConnStr = _postgres.GetConnectionString();
        }
        else
        {
            adminConnStr = Environment.GetEnvironmentVariable(ExternalConnectionVariable)!;
        }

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

        if (_postgres is not null)
        {
            await _postgres.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task Migration0003_AppliesTwice_Idempotent()
    {
        string sql = ReadMigration0003();
        for (int i = 0; i < 2; i++)
        {
            await this.ExecAsync(sql).ConfigureAwait(true);
        }

        Assert.True(await this.ScalarAsync<bool>("SELECT relforcerowsecurity FROM pg_class WHERE relname = 'push_device';").ConfigureAwait(true));
        Assert.Equal(1, await this.ScalarAsync<long>("SELECT count(*) FROM pg_trigger WHERE tgname = 'trg_notification_outbox_notify';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimPushJobs_TwoConcurrentClaimers_AreDisjoint()
    {
        (OrganizationId org, MemberId member, RoomId room) = await this.SeedOrganizationAsync("claim").ConfigureAwait(true);
        List<Guid> seeded = [];
        for (int i = 1; i <= 20; i++)
        {
            seeded.Add(await this.InsertOutboxAsync(org, member, room, seq: i).ConfigureAwait(true));
        }

        Task<IReadOnlyList<PushJob>> a = _store!.ClaimPushJobsAsync(org, 12);
        Task<IReadOnlyList<PushJob>> b = _store.ClaimPushJobsAsync(org, 12);
        IReadOnlyList<PushJob>[] claimed = await Task.WhenAll(a, b).ConfigureAwait(true);

        HashSet<Guid> first = [.. claimed[0].Select(static j => j.Entry.Id)];
        HashSet<Guid> second = [.. claimed[1].Select(static j => j.Entry.Id)];
        Assert.Empty(first.Intersect(second));
        Assert.Equal(20, first.Count + second.Count);
        Assert.Equal(seeded.Order(), first.Union(second).Order());
        Assert.All(claimed.SelectMany(static c => c), static j => Assert.Equal(1, j.Entry.Attempts));
        Assert.Equal(0, await this.ScalarAsync<long>($"SELECT count(*) FROM notification_outbox WHERE organization_id = '{org.Value}' AND state = 1;").ConfigureAwait(true));
    }

    [Fact]
    public async Task InsertIntoNotificationOutbox_EmitsNxPush_WithIdsOnly()
    {
        (OrganizationId org, MemberId member, RoomId room) = await this.SeedOrganizationAsync("notify").ConfigureAwait(true);

        NpgsqlConnection listener = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (listener.ConfigureAwait(true))
        {
            TaskCompletionSource<(string Channel, string Payload)> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
            listener.Notification += (_, e) => received.TrySetResult((e.Channel, e.Payload));
            using (NpgsqlCommand listen = new("LISTEN nx_push;", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            Guid id = await this.InsertOutboxAsync(org, member, room, seq: 1).ConfigureAwait(true);

            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(30));
            await listener.WaitAsync(cts.Token).ConfigureAwait(true);
            (string channel, string payload) = await received.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            Assert.Equal("nx_push", channel);
            Assert.Equal($"{org.Value:D}:{id:D}", payload);
        }
    }

    [Fact]
    public async Task OtherOrganization_CannotSeeDevicesOrJobs()
    {
        (OrganizationId orgA, MemberId memberA, RoomId roomA) = await this.SeedOrganizationAsync("iso-a").ConfigureAwait(true);
        (OrganizationId orgB, _, _) = await this.SeedOrganizationAsync("iso-b").ConfigureAwait(true);

        PushDeviceRecord device = await _store!.UpsertDeviceAsync(NewDevice(orgA, memberA, PushProvider.Fcm, PushPlatform.Android, "tok-a")).ConfigureAwait(true);
        Guid jobId = await this.InsertOutboxAsync(orgA, memberA, roomA, seq: 1).ConfigureAwait(true);

        Assert.Empty(await _store.ListActiveDevicesAsync(orgB, memberA).ConfigureAwait(true));
        Assert.Empty(await _store.ClaimPushJobsAsync(orgB, 100).ConfigureAwait(true));

        await _store.InvalidateDeviceAsync(orgB, device.Id).ConfigureAwait(true);
        await _store.MarkPushJobSentAsync(orgB, jobId).ConfigureAwait(true);

        _ = Assert.Single(await _store.ListActiveDevicesAsync(orgA, memberA).ConfigureAwait(true));
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM notification_outbox WHERE organization_id = '{orgA.Value}' AND id = '{jobId}' AND state = 1;").ConfigureAwait(true));

        IReadOnlyList<PushJob> claimed = await _store.ClaimPushJobsAsync(orgA, 100).ConfigureAwait(true);
        PushJob job = Assert.Single(claimed);
        Assert.Equal(device.Id, Assert.Single(job.Devices).Id);
    }

    [Fact]
    public async Task UpsertDevice_DuplicateProviderToken_KeepsOneRow()
    {
        (OrganizationId org, MemberId member, _) = await this.SeedOrganizationAsync("dup").ConfigureAwait(true);

        PushDeviceRecord first = await _store!.UpsertDeviceAsync(NewDevice(org, member, PushProvider.Fcm, PushPlatform.Android, "same-token")).ConfigureAwait(true);
        await _store.InvalidateDeviceAsync(org, first.Id).ConfigureAwait(true);
        PushDeviceRecord second = await _store.UpsertDeviceAsync(NewDevice(org, member, PushProvider.Fcm, PushPlatform.Android, "same-token") with { Locale = "en-US" }).ConfigureAwait(true);

        Assert.Equal(first.Id, second.Id);
        Assert.Null(second.InvalidatedAt);
        Assert.Equal("en-US", second.Locale);
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM push_device WHERE organization_id = '{org.Value}';").ConfigureAwait(true));

        PushDeviceRecord otherProvider = await _store.UpsertDeviceAsync(NewDevice(org, member, PushProvider.Apns, PushPlatform.MacOs, "same-token")).ConfigureAwait(true);
        Assert.NotEqual(first.Id, otherProvider.Id);
    }

    [Theory]
    [InlineData("https://evil.example.com/x")]
    [InlineData("http://db5.notify.windows.com/x")]
    [InlineData("https://notify.windows.com.evil.example.com/x")]
    public async Task UpsertDevice_NonWindowsWnsChannel_IsRejected(string channel)
    {
        (OrganizationId org, MemberId member, _) = await this.SeedOrganizationAsync("wns").ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ArgumentException>(
            () => _store!.UpsertDeviceAsync(NewDevice(org, member, PushProvider.Wns, PushPlatform.Windows, channel))).ConfigureAwait(true);

        Assert.Equal(0, await this.ScalarAsync<long>($"SELECT count(*) FROM push_device WHERE organization_id = '{org.Value}';").ConfigureAwait(true));

        PushDeviceRecord ok = await _store!.UpsertDeviceAsync(NewDevice(org, member, PushProvider.Wns, PushPlatform.Windows, "https://db5.notify.windows.com/?token=abc")).ConfigureAwait(true);
        Assert.Equal(PushProvider.Wns, ok.Provider);
    }

    [Fact]
    public async Task JobLifecycle_RetrySentFailedNoDevice_AndStaleClaimRelease()
    {
        (OrganizationId org, MemberId member, RoomId room) = await this.SeedOrganizationAsync("life").ConfigureAwait(true);
        Guid a = await this.InsertOutboxAsync(org, member, room, seq: 1).ConfigureAwait(true);
        Guid b = await this.InsertOutboxAsync(org, member, room, seq: 2).ConfigureAwait(true);
        Guid c = await this.InsertOutboxAsync(org, member, room, seq: 3).ConfigureAwait(true);

        IReadOnlyList<PushJob> claimed = await _store!.ClaimPushJobsAsync(org, 100).ConfigureAwait(true);
        Assert.Equal(3, claimed.Count);
        Assert.All(claimed, static j => Assert.Empty(j.Devices));

        DateTimeOffset later = DateTimeOffset.UtcNow.AddHours(1);
        await _store.RetryPushJobAsync(org, a, "retry", later).ConfigureAwait(true);
        await _store.MarkPushJobSentAsync(org, b).ConfigureAwait(true);
        await _store.MarkPushJobNoDeviceAsync(org, c, "provider_disabled").ConfigureAwait(true);

        Assert.Equal(1, await this.StateAsync(org, a).ConfigureAwait(true));
        Assert.Equal(3, await this.StateAsync(org, b).ConfigureAwait(true));
        Assert.Equal(5, await this.StateAsync(org, c).ConfigureAwait(true));
        Assert.Empty(await _store.ClaimPushJobsAsync(org, 100).ConfigureAwait(true));

        await this.ExecAsync($"UPDATE notification_outbox SET due_at = now() - interval '1 second' WHERE organization_id = '{org.Value}' AND id = '{a}';").ConfigureAwait(true);
        PushJob again = Assert.Single(await _store.ClaimPushJobsAsync(org, 100).ConfigureAwait(true));
        Assert.Equal(2, again.Entry.Attempts);

        await _store.FailPushJobAsync(org, a, "retries_exhausted").ConfigureAwait(true);
        Assert.Equal(4, await this.StateAsync(org, a).ConfigureAwait(true));

        Guid d = await this.InsertOutboxAsync(org, member, room, seq: 4).ConfigureAwait(true);
        _ = await _store.ClaimPushJobsAsync(org, 100).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE notification_outbox SET claimed_at = now() - interval '1 hour' WHERE organization_id = '{org.Value}' AND id = '{d}';").ConfigureAwait(true);
        Assert.Equal(1, await _store.ReleaseStaleClaimsAsync(org, TimeSpan.FromMinutes(5)).ConfigureAwait(true));
        Assert.Equal(1, await this.StateAsync(org, d).ConfigureAwait(true));

        Guid e = await this.InsertOutboxAsync(org, member, room, seq: 5).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE notification_outbox SET state = 2, attempts = 5, claimed_at = now() - interval '1 hour' WHERE organization_id = '{org.Value}' AND id = '{e}';").ConfigureAwait(true);
        _ = await _store.ReleaseStaleClaimsAsync(org, TimeSpan.FromMinutes(5)).ConfigureAwait(true);
        Assert.Equal(4, await this.StateAsync(org, e).ConfigureAwait(true));
    }

    [Fact]
    public async Task InvalidateDevicesForSession_TouchesOnlyThatSessionAndOrganization()
    {
        (OrganizationId orgA, MemberId memberA, _) = await this.SeedOrganizationAsync("sessa").ConfigureAwait(true);
        (OrganizationId orgB, MemberId memberB, _) = await this.SeedOrganizationAsync("sessb").ConfigureAwait(true);
        Guid sessionOne = Guid.CreateVersion7();
        Guid sessionTwo = Guid.CreateVersion7();

        PushDeviceRecord inSession = await _store!.UpsertDeviceAsync(NewDevice(orgA, memberA, PushProvider.Fcm, PushPlatform.Android, "s1") with { DeviceSessionId = sessionOne }).ConfigureAwait(true);
        PushDeviceRecord otherSession = await _store.UpsertDeviceAsync(NewDevice(orgA, memberA, PushProvider.Fcm, PushPlatform.Android, "s2") with { DeviceSessionId = sessionTwo }).ConfigureAwait(true);
        PushDeviceRecord otherOrg = await _store.UpsertDeviceAsync(NewDevice(orgB, memberB, PushProvider.Fcm, PushPlatform.Android, "s3") with { DeviceSessionId = sessionOne }).ConfigureAwait(true);

        Assert.Equal(1, await _store.InvalidateDevicesForSessionAsync(orgA, sessionOne).ConfigureAwait(true));

        IReadOnlyList<PushDeviceRecord> activeA = await _store.ListActiveDevicesAsync(orgA, memberA).ConfigureAwait(true);
        Assert.Equal(otherSession.Id, Assert.Single(activeA).Id);
        _ = Assert.Single(await _store.ListActiveDevicesAsync(orgB, memberB).ConfigureAwait(true));
        Assert.Equal(otherOrg.Id, (await _store.ListActiveDevicesAsync(orgB, memberB).ConfigureAwait(true))[0].Id);

        // Invalidated, never deleted.
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM push_device WHERE organization_id = '{orgA.Value}' AND id = '{inSession.Id}' AND invalidated_at IS NOT NULL;").ConfigureAwait(true));
    }

    [Fact]
    public async Task InvalidateOwnedDevice_RequiresOwnerAndOrganization()
    {
        (OrganizationId org, MemberId owner, _) = await this.SeedOrganizationAsync("own").ConfigureAwait(true);
        (OrganizationId otherOrg, _, _) = await this.SeedOrganizationAsync("own2").ConfigureAwait(true);
        MemberId stranger = MemberId.NewVersion7();
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{org.Value}', '{stranger.Value}', 'Other', 1, 1);").ConfigureAwait(true);
        PushDeviceRecord device = await _store!.UpsertDeviceAsync(NewDevice(org, owner, PushProvider.Fcm, PushPlatform.Android, "own-token")).ConfigureAwait(true);

        Assert.False(await _store.InvalidateOwnedDeviceAsync(org, stranger, device.Id).ConfigureAwait(true));
        Assert.False(await _store.InvalidateOwnedDeviceAsync(otherOrg, owner, device.Id).ConfigureAwait(true));
        _ = Assert.Single(await _store.ListActiveDevicesAsync(org, owner).ConfigureAwait(true));

        Assert.True(await _store.InvalidateOwnedDeviceAsync(org, owner, device.Id).ConfigureAwait(true));
        Assert.Empty(await _store.ListActiveDevicesAsync(org, owner).ConfigureAwait(true));
    }

    [Fact]
    public async Task TrimActiveDevices_KeepsNewestAndMemberInvalidationIsScoped()
    {
        (OrganizationId org, MemberId member, _) = await this.SeedOrganizationAsync("trim").ConfigureAwait(true);
        (OrganizationId otherOrg, MemberId otherMember, _) = await this.SeedOrganizationAsync("trim2").ConfigureAwait(true);
        for (int i = 0; i < 5; i++)
        {
            _ = await _store!.UpsertDeviceAsync(NewDevice(org, member, PushProvider.Fcm, PushPlatform.Android, $"t{i}")).ConfigureAwait(true);
            await Task.Delay(5).ConfigureAwait(true);
        }

        _ = await _store!.UpsertDeviceAsync(NewDevice(otherOrg, otherMember, PushProvider.Fcm, PushPlatform.Android, "t0")).ConfigureAwait(true);

        Assert.Equal(2, await _store.TrimActiveDevicesAsync(org, member, 3).ConfigureAwait(true));
        IReadOnlyList<PushDeviceRecord> active = await _store.ListActiveDevicesAsync(org, member).ConfigureAwait(true);
        Assert.Equal(["t2", "t3", "t4"], [.. active.Select(d => d.Token).Order()]);

        Assert.Equal(3, await _store.InvalidateDevicesForMemberAsync(org, member).ConfigureAwait(true));
        Assert.Empty(await _store.ListActiveDevicesAsync(org, member).ConfigureAwait(true));
        _ = Assert.Single(await _store.ListActiveDevicesAsync(otherOrg, otherMember).ConfigureAwait(true));
    }

    private static PushDeviceRecord NewDevice(OrganizationId org, MemberId member, PushProvider provider, PushPlatform platform, string token) => new()
    {
        OrganizationId = org,
        Id = Guid.CreateVersion7(),
        MemberId = member,
        Provider = provider,
        Platform = platform,
        Token = token,
    };

    private static string ReadMigration0003()
    {
        Assembly infra = typeof(SqlMigrationRunner).Assembly;
        using Stream stream = infra.GetManifestResourceStream("Nx.Infrastructure.Migrations.Scripts.0003_push_delivery.sql")
            ?? throw new InvalidOperationException("Missing 0003 migration resource.");
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private async Task<(OrganizationId Org, MemberId Member, RoomId Room)> SeedOrganizationAsync(string slug)
    {
        OrganizationId org = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();
        RoomId room = RoomId.NewVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES ('{org.Value}', '{slug}-{org.Value:N}', 'Org {slug}', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{org.Value}', '{member.Value}', 'Member', 1, 1);
            INSERT INTO room (organization_id, id, kind, name, created_by) VALUES ('{org.Value}', '{room.Value}', 2, 'general', '{member.Value}');
            """).ConfigureAwait(false);
        return (org, member, room);
    }

    private async Task<Guid> InsertOutboxAsync(OrganizationId org, MemberId member, RoomId room, long seq)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            $"INSERT INTO notification_outbox (organization_id, id, member_id, room_id, seq, reason, due_at) VALUES ('{org.Value}', '{id}', '{member.Value}', '{room.Value}', {seq}, 1, now() - interval '1 second');")
            .ConfigureAwait(false);
        return id;
    }

    private async Task<short> StateAsync(OrganizationId org, Guid id)
        => await this.ScalarAsync<short>($"SELECT state FROM notification_outbox WHERE organization_id = '{org.Value}' AND id = '{id}';").ConfigureAwait(false);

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
}
