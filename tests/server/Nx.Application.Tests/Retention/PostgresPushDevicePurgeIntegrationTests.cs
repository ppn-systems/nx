// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Push;
using Nx.Application.Push;
using Nx.Application.Retention;
using Nx.Application.Tests.Push;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Push;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Push;
using Nx.Domain.Retention;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Push;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Retention;

/// <summary>The purge of ended push registrations against PostgreSQL.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresPushDevicePurgeIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_cutoff = s_now.AddDays(-7);

    private readonly PostgresTestDatabase _postgres = new();
    private readonly FakeTimeProvider _time = new(s_now);

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _admin = PostgresDataSourceFactory.Create(adminConnStr);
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

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtime = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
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
    public async Task Pass_DeletesRegistrationsEndedMoreThanSevenDaysAgo_AndKeepsTheYoungerAndTheActive()
    {
        (OrganizationId organization, MemberId member) = await this.SeedMemberAsync("ages").ConfigureAwait(true);
        (OrganizationId other, MemberId otherMember) = await this.SeedMemberAsync("ages-b").ConfigureAwait(true);
        _ = await this.SeedDeviceAsync(organization, member, s_cutoff.AddSeconds(-1)).ConfigureAwait(true);
        _ = await this.SeedDeviceAsync(organization, member, s_cutoff.AddDays(-300)).ConfigureAwait(true);
        Guid atTheLimit = await this.SeedDeviceAsync(organization, member, s_cutoff).ConfigureAwait(true);
        Guid sixDays = await this.SeedDeviceAsync(organization, member, s_now.AddDays(-6)).ConfigureAwait(true);
        // Signed in: the same pass ends the registration of a device without a live session.
        Guid session = await this.SeedSessionAsync(organization, member).ConfigureAwait(true);
        Guid active = await this.SeedDeviceAsync(organization, member, invalidatedAt: null).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE push_device SET device_session_id = '{session}' WHERE id = '{active}';").ConfigureAwait(true);
        Guid elsewhere = await this.SeedDeviceAsync(other, otherMember, s_cutoff.AddDays(-300)).ConfigureAwait(true);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(0, result.StepsFailed);
        Assert.Equal(2, result.PushDevicesDeleted);
        Assert.Equal(new[] { atTheLimit, sixDays, active }.Order(), await this.DeviceIdsAsync(organization).ConfigureAwait(true));
        Assert.Equal([elsewhere], await this.DeviceIdsAsync(other).ConfigureAwait(true));
        Assert.True(await this.IsActiveAsync(active).ConfigureAwait(true));
    }

    // The superuser connection bypasses row-level security, so only the predicates of the statement separate the organizations.
    [Fact]
    public async Task Purge_LeavesTheRowsOfAnotherOrganization_ByItsOwnPredicates()
    {
        (OrganizationId organizationA, MemberId memberA) = await this.SeedMemberAsync("x-a").ConfigureAwait(true);
        (OrganizationId organizationB, MemberId memberB) = await this.SeedMemberAsync("x-b").ConfigureAwait(true);
        Guid shared = Guid.CreateVersion7();
        Guid ofB = await this.SeedDeviceAsync(organizationB, memberB, s_cutoff.AddDays(-2)).ConfigureAwait(true);
        _ = await this.SeedDeviceAsync(organizationB, memberB, s_cutoff.AddDays(-1), shared).ConfigureAwait(true);
        _ = await this.SeedDeviceAsync(organizationA, memberA, s_cutoff.AddDays(-1), shared).ConfigureAwait(true);

        int deleted = await new PostgresRetentionStore(_admin!)
            .PurgeInvalidatedPushDevicesAsync(organizationA, s_cutoff, 1).ConfigureAwait(true);

        Assert.Equal(1, deleted);
        Assert.Empty(await this.DeviceIdsAsync(organizationA).ConfigureAwait(true));
        Assert.Equal(new[] { ofB, shared }.Order(), await this.DeviceIdsAsync(organizationB).ConfigureAwait(true));
    }

    [Fact]
    public async Task Purge_OfAnOrganizationUnderLegalHold_DeletesNothing()
    {
        (OrganizationId organization, MemberId member) = await this.SeedMemberAsync("hold").ConfigureAwait(true);
        Guid old = await this.SeedDeviceAsync(organization, member, s_cutoff.AddDays(-30)).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE organization SET legal_hold = true WHERE id = '{organization.Value}';").ConfigureAwait(true);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(0, result.StepsFailed);
        Assert.Equal(0, result.PushDevicesDeleted);
        Assert.Equal([old], await this.DeviceIdsAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task Purge_StaysWithinItsLimit()
    {
        (OrganizationId organization, MemberId member) = await this.SeedMemberAsync("limit").ConfigureAwait(true);
        for (int i = 0; i < 3; i++)
        {
            _ = await this.SeedDeviceAsync(organization, member, s_cutoff.AddDays(-1)).ConfigureAwait(true);
        }

        int deleted = await new PostgresRetentionStore(_runtime!)
            .PurgeInvalidatedPushDevicesAsync(organization, s_cutoff, 2).ConfigureAwait(true);

        Assert.Equal(2, deleted);
        _ = Assert.Single(await this.DeviceIdsAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task Purge_LeavesARowThatItsDeviceIsRegisteringAgain_WithoutWaiting_AndTheRowStaysActive()
    {
        (OrganizationId organization, MemberId member) = await this.SeedMemberAsync("again").ConfigureAwait(true);
        const string Token = "again-token";
        Guid revived = await this.SeedDeviceAsync(organization, member, s_cutoff.AddDays(-1), token: Token).ConfigureAwait(true);
        _ = await this.SeedDeviceAsync(organization, member, s_cutoff.AddDays(-1)).ConfigureAwait(true);
        PostgresRetentionStore store = new(_runtime!);

        NpgsqlConnection holder = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (transaction.ConfigureAwait(true))
            {
                // The registration itself, not yet committed: the purge still sees the ended row.
                using (NpgsqlCommand register = new(PushSql.UpsertDevice, holder, transaction))
                {
                    object[] values = [organization.Value, Guid.CreateVersion7(), member.Value, Guid.CreateVersion7(), (short)PushProvider.Fcm, (short)PushPlatform.Android, Token, "app", "vi-VN", s_now];
                    foreach (object value in values)
                    {
                        _ = register.Parameters.Add(new NpgsqlParameter { Value = value });
                    }

                    _ = await register.ExecuteNonQueryAsync().ConfigureAwait(true);
                }

                int deleted = await store.PurgeInvalidatedPushDevicesAsync(organization, s_cutoff, 10)
                    .WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

                Assert.Equal(1, deleted);
                await transaction.CommitAsync().ConfigureAwait(true);
            }
        }

        Assert.Equal([revived], await this.DeviceIdsAsync(organization).ConfigureAwait(true));
        Assert.True(await this.IsActiveAsync(revived).ConfigureAwait(true));
    }

    [Fact]
    public async Task ADeviceWhoseEndedRowWasDeleted_RegistersTheSameTokenAgain_AndGetsItsNotifications()
    {
        (OrganizationId organization, MemberId member) = await this.SeedMemberAsync("back").ConfigureAwait(true);
        Guid session = await this.SeedSessionAsync(organization, member).ConfigureAwait(true);
        PostgresPushDeliveryStore push = new(_runtime!, _time);
        PushDeviceService devices = new(push);
        RequestContext context = new()
        {
            OrganizationId = organization,
            MemberId = member,
            DeviceSessionId = new DeviceSessionId(session),
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions([]),
        };
        RegisterPushDeviceCommand command = new() { Provider = PushProvider.Fcm, Platform = PushPlatform.Android, Token = "back-token" };
        RegisterPushDeviceOutcome first = await devices.RegisterAsync(context, command).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await devices.UnregisterAsync(context, first.DeviceId).ConfigureAwait(true));

        _time.Advance(TimeSpan.FromDays(8));
        RetentionPassResult pass = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);
        Assert.Equal(1, pass.PushDevicesDeleted);
        Assert.Empty(await this.DeviceIdsAsync(organization).ConfigureAwait(true));

        RegisterPushDeviceOutcome second = await devices.RegisterAsync(context, command).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, second.Status);
        Assert.NotEqual(first.DeviceId, second.DeviceId);
        Guid room = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO room (organization_id, id, kind, name, created_by) VALUES ('{organization.Value}', '{room}', 2, 'general', '{member.Value}');
            INSERT INTO room_member (organization_id, room_id, member_id) VALUES ('{organization.Value}', '{room}', '{member.Value}');
            INSERT INTO notification_outbox (organization_id, id, member_id, room_id, seq, reason, due_at)
            VALUES ('{organization.Value}', '{Guid.CreateVersion7()}', '{member.Value}', '{room}', 1, 1, '{Iso(s_now)}');
            """).ConfigureAwait(true);
        PushJob job = Assert.Single(await push.ClaimPushJobsAsync(organization, 10).ConfigureAwait(true));
        PushDeviceRecord reached = Assert.Single(job.Devices);
        Assert.Equal((second.DeviceId, "back-token"), (reached.Id, reached.Token));
    }

    private static string Iso(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss+00", CultureInfo.InvariantCulture);

    private RetentionPurgeService Service()
        => new(
            new PostgresRetentionStore(_runtime!),
            new PostgresStorageObjectDeletionQueue(_runtime!),
            new FakeStoredObjectClient(),
            new GlobalRetentionPolicyProvider(RetentionPolicy.Defaults),
            _time,
            RetentionFailureLogger.Instance);

    private async Task<(OrganizationId Organization, MemberId Member)> SeedMemberAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{organization.Value}', '{member.Value}', 'Member', 1, 1);
            """).ConfigureAwait(false);
        return (organization, member);
    }

    private async Task<Guid> SeedSessionAsync(OrganizationId organization, MemberId member)
    {
        Guid session = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO device_session (organization_id, id, member_id, device_id, device_name, token_hash, idle_expires_at, absolute_expires_at)
            VALUES ('{organization.Value}', '{session}', '{member.Value}', '{Guid.CreateVersion7()}', 'Phone', decode('00', 'hex'), '{Iso(s_now.AddDays(90))}', '{Iso(s_now.AddDays(90))}');
            """).ConfigureAwait(false);
        return session;
    }

    private async Task<bool> IsActiveAsync(Guid device)
        => await this.ScalarAsync<bool>($"SELECT invalidated_at IS NULL FROM push_device WHERE id = '{device}';").ConfigureAwait(false);

    private async Task<Guid> SeedDeviceAsync(
        OrganizationId organization,
        MemberId member,
        DateTimeOffset? invalidatedAt,
        Guid? id = null,
        string? token = null)
    {
        Guid device = id ?? Guid.CreateVersion7();
        string invalidated = invalidatedAt is { } at ? $"'{Iso(at)}'" : "NULL";
        // Created long ago, so that only invalidated_at can decide which rows are old.
        string created = Iso(s_now.AddDays(-900));
        await this.ExecAsync(
            $"""
            INSERT INTO push_device (organization_id, id, member_id, provider, platform, token, created_at, updated_at, invalidated_at)
            VALUES ('{organization.Value}', '{device}', '{member.Value}', {(short)PushProvider.Fcm}, {(short)PushPlatform.Android}, '{token ?? Guid.NewGuid().ToString("N")}', '{created}', '{created}', {invalidated});
            """).ConfigureAwait(false);
        return device;
    }

    private async Task<IEnumerable<Guid>> DeviceIdsAsync(OrganizationId organization)
        => await this.ScalarAsync<object>($"SELECT array_agg(id) FROM push_device WHERE organization_id = '{organization.Value}';").ConfigureAwait(false) is Guid[] ids
            ? ids.Order().ToArray()
            : [];

    private async Task<T> ScalarAsync<T>(string sql)
    {
        NpgsqlConnection conn = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            return (T)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection conn = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }
}
