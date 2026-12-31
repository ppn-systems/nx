// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Application.Tests.Push;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Announcements;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Push;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Push;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Identity;

[Trait("Category", "Integration")]
public sealed class AnnouncementStoreIntegrationTests : IAsyncLifetime
{
    private const string Secret = "Bimat-tieu-de";

    private readonly PostgresTestDatabase _postgres = new();
    private readonly DateTimeOffset _now = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string connection = _postgres.GetConnectionString();
        _admin = PostgresDataSourceFactory.Create(connection);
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
        NpgsqlConnectionStringBuilder runtime = new(connection) { Username = "nx_runtime", Password = "nx_runtime_test" };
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
    public async Task AnAnnouncement_IsSeenOnlyInItsOrganization_AndClosedPerMember()
    {
        (OrganizationId organization, MemberId author) = await this.SeedOrganizationAsync().ConfigureAwait(true);
        (OrganizationId other, MemberId stranger) = await this.SeedOrganizationAsync().ConfigureAwait(true);
        PostgresAnnouncementStore store = this.Store();

        Assert.Equal(OpStatus.Ok, await store.CreateAsync(organization, author, this.Draft(0, 24), _now).ConfigureAwait(true));
        MemberAnnouncement mine = Assert.Single(await store.ListActiveAsync(organization, author, _now).ConfigureAwait(true));
        Assert.Empty(await store.ListActiveAsync(other, stranger, _now).ConfigureAwait(true));
        Assert.Empty(await store.ListAsync(other, null, Guid.Empty, 10).ConfigureAwait(true));
        Assert.Equal((OpStatus.NotFound, false), await store.DismissAsync(other, stranger, mine.Id, _now).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await store.WithdrawAsync(other, stranger, mine.Id, _now).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await store.EndAsync(other, stranger, mine.Id, _now).ConfigureAwait(true));

        // A member who joins after the start sees it too, and each closes it for their own account only.
        MemberId later = await this.SeedMemberAsync(organization).ConfigureAwait(true);
        Assert.False(Assert.Single(await store.ListActiveAsync(organization, later, _now).ConfigureAwait(true)).Dismissed);
        Assert.Equal((OpStatus.Ok, true), await store.DismissAsync(organization, later, mine.Id, _now).ConfigureAwait(true));
        Assert.Equal((OpStatus.Ok, false), await store.DismissAsync(organization, later, mine.Id, _now).ConfigureAwait(true));
        Assert.True(Assert.Single(await store.ListActiveAsync(organization, later, _now).ConfigureAwait(true)).Dismissed);
        Assert.False(Assert.Single(await store.ListActiveAsync(organization, author, _now).ConfigureAwait(true)).Dismissed);
        Assert.Equal(1, Assert.Single(await store.ListAsync(organization, null, Guid.Empty, 10).ConfigureAwait(true)).ConfirmedCount);
    }

    [Fact]
    public async Task TheLimit_TheEnd_AndTheWithdrawal_Hold()
    {
        (OrganizationId organization, MemberId author) = await this.SeedOrganizationAsync().ConfigureAwait(true);
        PostgresAnnouncementStore store = this.Store();

        OpStatus[] results = await Task.WhenAll(Enumerable.Range(0, 7)
            .Select(_ => store.CreateAsync(organization, author, this.Draft(0, 24), _now))).ConfigureAwait(true);
        Assert.Equal(5, results.Count(static s => s == OpStatus.Ok));
        Assert.Equal(2, results.Count(static s => s == OpStatus.Conflict));

        IReadOnlyList<ManagedAnnouncement> all = await store.ListAsync(organization, null, Guid.Empty, 10).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await store.EndAsync(organization, author, all[0].Id, _now.AddMinutes(1)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Stale, await store.EndAsync(organization, author, all[0].Id, _now.AddMinutes(2)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await store.WithdrawAsync(organization, author, all[1].Id, _now.AddMinutes(2)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Stale, await store.UpdatePlannedAsync(organization, author, all[1].Id, this.Draft(1, 2), _now, _now.AddMinutes(2)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Stale, await store.UpdatePlannedAsync(organization, author, all[2].Id, this.Draft(1, 2), _now, _now.AddMinutes(2)).ConfigureAwait(true));
        Assert.Equal(3, (await store.ListActiveAsync(organization, author, _now.AddMinutes(3)).ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task AStart_IsHandledOnceAcrossRestarts_AndPushesOnlyImportantOnesToReachableActiveMembers()
    {
        (OrganizationId organization, MemberId author) = await this.SeedOrganizationAsync().ConfigureAwait(true);
        MemberId reachable = await this.SeedMemberAsync(organization, devices: 2).ConfigureAwait(true);
        _ = await this.SeedMemberAsync(organization).ConfigureAwait(true);
        _ = await this.SeedMemberAsync(organization, devices: 1, status: 3).ConfigureAwait(true);
        _ = await this.SeedMemberAsync(organization, devices: 1, erased: true).ConfigureAwait(true);
        PostgresAnnouncementStore store = this.Store();
        Assert.Equal(OpStatus.Ok, await store.CreateAsync(organization, author, this.Draft(1, 2, AnnouncementLevel.Important), _now).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await store.CreateAsync(organization, author, this.Draft(1, 2), _now).ConfigureAwait(true));

        Assert.False(await store.ProcessDueAsync(organization, _now).ConfigureAwait(true));
        Assert.True(await store.ProcessDueAsync(organization, _now.AddMinutes(61)).ConfigureAwait(true));

        // A second process, or this one after a restart, finds nothing left to do.
        Assert.False(await this.Store().ProcessDueAsync(organization, _now.AddMinutes(62)).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync($"SELECT count(*) FROM notification_outbox WHERE organization_id = '{organization.Value}'").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync($"SELECT count(*) FROM notification_outbox WHERE member_id = '{reachable.Value}' AND room_id IS NULL AND announcement_id IS NOT NULL").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM announcement_receipt").ConfigureAwait(true));

        // The end, reached while nothing ran, is handled by the first sweep afterwards.
        Assert.True(await this.Store().ProcessDueAsync(organization, _now.AddHours(3)).ConfigureAwait(true));
        Assert.False(await this.Store().ProcessDueAsync(organization, _now.AddHours(3)).ConfigureAwait(true));

        // Neither the queued notification nor the audit log holds the title or the text.
        Assert.Equal(0L, await this.ScalarAsync($"SELECT (SELECT count(*) FROM audit_log a WHERE a::text LIKE '%{Secret}%') + (SELECT count(*) FROM notification_outbox n WHERE n::text LIKE '%{Secret}%')").ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync($"SELECT count(*) FROM audit_log WHERE organization_id = '{organization.Value}'").ConfigureAwait(true));
    }

    [Fact]
    public async Task TheQueuedPush_IsClaimedForDeliveryWithoutARoom()
    {
        (OrganizationId organization, MemberId author) = await this.SeedOrganizationAsync().ConfigureAwait(true);
        _ = await this.SeedMemberAsync(organization, devices: 1).ConfigureAwait(true);
        PostgresAnnouncementStore store = this.Store();
        Assert.Equal(OpStatus.Ok, await store.CreateAsync(organization, author, this.Draft(0, 24, AnnouncementLevel.Important), _now).ConfigureAwait(true));
        Assert.True(await store.ProcessDueAsync(organization, _now).ConfigureAwait(true));

        PushJob job = Assert.Single(await new PostgresPushDeliveryStore(_runtime!).ClaimPushJobsAsync(organization, 10).ConfigureAwait(true));

        Assert.Equal(NotificationReason.Announcement, job.Entry.Reason);
        Assert.Equal((RoomId.Empty, 0L), (job.Entry.RoomId, job.Entry.RoomSeq));
        _ = Assert.Single(job.Devices);
    }

    [Fact]
    public async Task WithdrawingBeforeThePushLeft_TakesItOutOfTheQueue()
    {
        (OrganizationId organization, MemberId author) = await this.SeedOrganizationAsync().ConfigureAwait(true);
        _ = await this.SeedMemberAsync(organization, devices: 1).ConfigureAwait(true);
        PostgresAnnouncementStore store = this.Store();
        Assert.Equal(OpStatus.Ok, await store.CreateAsync(organization, author, this.Draft(0, 24, AnnouncementLevel.Important), _now).ConfigureAwait(true));
        Assert.True(await store.ProcessDueAsync(organization, _now).ConfigureAwait(true));
        Guid id = Assert.Single(await store.ListActiveAsync(organization, author, _now).ConfigureAwait(true)).Id;

        Assert.Equal(OpStatus.Ok, await store.WithdrawAsync(organization, author, id, _now.AddSeconds(1)).ConfigureAwait(true));

        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM notification_outbox").ConfigureAwait(true));
    }

    [Fact]
    public async Task ACorrection_ThatWaitedWhileTheStartWasHandled_IsStale()
    {
        (OrganizationId organization, MemberId author) = await this.SeedOrganizationAsync().ConfigureAwait(true);
        PostgresAnnouncementStore store = this.Store();
        Assert.Equal(OpStatus.Ok, await store.CreateAsync(organization, author, this.Draft(1, 2), _now).ConfigureAwait(true));
        ManagedAnnouncement planned = Assert.Single(await store.ListAsync(organization, null, Guid.Empty, 10).ConfigureAwait(true));
        NpgsqlConnection worker = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (worker.ConfigureAwait(true))
        {
            NpgsqlTransaction handling = await worker.BeginTransactionAsync().ConfigureAwait(true);
            await using (handling.ConfigureAwait(true))
            {
                using (NpgsqlCommand mark = new($"UPDATE announcement SET started_at = starts_at WHERE organization_id = '{organization.Value}' AND id = '{planned.Id}'", worker, handling))
                {
                    _ = await mark.ExecuteNonQueryAsync().ConfigureAwait(true);
                }

                // The service read its clock a minute before the start, then had to wait for the row.
                Task<OpStatus> correction = store.UpdatePlannedAsync(organization, author, planned.Id, this.Draft(3, 4), planned.UpdatedAt, _now.AddMinutes(59));
                await this.UntilBlockedAsync(correction).ConfigureAwait(true);
                await handling.CommitAsync().ConfigureAwait(true);

                Assert.Equal(OpStatus.Stale, await correction.ConfigureAwait(true));
            }
        }
    }

    [Fact]
    public async Task ACorrectionOfAnOlderVersion_IsStale()
    {
        (OrganizationId organization, MemberId author) = await this.SeedOrganizationAsync().ConfigureAwait(true);
        PostgresAnnouncementStore store = this.Store();
        Assert.Equal(OpStatus.Ok, await store.CreateAsync(organization, author, this.Draft(1, 2), _now).ConfigureAwait(true));
        ManagedAnnouncement read = Assert.Single(await store.ListAsync(organization, null, Guid.Empty, 10).ConfigureAwait(true));
        DateTimeOffset seen = DateTimeOffset.FromUnixTimeMilliseconds(read.UpdatedAt.ToUnixTimeMilliseconds());

        // Even within the same millisecond the second writer is told.
        Assert.Equal(OpStatus.Ok, await store.UpdatePlannedAsync(organization, author, read.Id, this.Draft(1, 3), seen, _now).ConfigureAwait(true));
        Assert.Equal(OpStatus.Stale, await store.UpdatePlannedAsync(organization, author, read.Id, this.Draft(1, 4), seen, _now).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APushPutBackForRetry_IsNotSentOnceTheAnnouncementIsOver(bool withdraw)
    {
        (OrganizationId organization, MemberId author) = await this.SeedOrganizationAsync().ConfigureAwait(true);
        _ = await this.SeedMemberAsync(organization, devices: 1).ConfigureAwait(true);
        PostgresAnnouncementStore store = this.Store();
        Assert.Equal(OpStatus.Ok, await store.CreateAsync(organization, author, this.Draft(0, 1, AnnouncementLevel.Important), _now).ConfigureAwait(true));
        Assert.True(await store.ProcessDueAsync(organization, _now).ConfigureAwait(true));
        Guid id = Assert.Single(await store.ListActiveAsync(organization, author, _now).ConfigureAwait(true)).Id;
        FakeTimeProvider clock = new(_now.AddSeconds(1));
        PostgresPushDeliveryStore pushes = new(_runtime!, clock);
        PushJob claimed = Assert.Single(await pushes.ClaimPushJobsAsync(organization, 10).ConfigureAwait(true));
        if (withdraw)
        {
            Assert.Equal(OpStatus.Ok, await store.WithdrawAsync(organization, author, id, _now.AddSeconds(2)).ConfigureAwait(true));
        }

        await pushes.RecordPushOutcomesAsync(organization, [new PushJobOutcome { OutboxId = claimed.Entry.Id, State = PushDeliveryState.Pending, FailureCode = "retry", DueAt = _now.AddSeconds(3) }]).ConfigureAwait(true);
        clock.Advance(withdraw ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(61));

        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM notification_outbox WHERE state = 1").ConfigureAwait(true));
        Assert.Empty(await pushes.ClaimPushJobsAsync(organization, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task TheEnd_TakesWhatWasNotSentOutOfTheQueue()
    {
        (OrganizationId organization, MemberId author) = await this.SeedOrganizationAsync().ConfigureAwait(true);
        _ = await this.SeedMemberAsync(organization, devices: 1).ConfigureAwait(true);
        PostgresAnnouncementStore store = this.Store();
        Assert.Equal(OpStatus.Ok, await store.CreateAsync(organization, author, this.Draft(0, 1, AnnouncementLevel.Important), _now).ConfigureAwait(true));
        Assert.True(await store.ProcessDueAsync(organization, _now).ConfigureAwait(true));
        Assert.Empty(await new PostgresPushDeliveryStore(_runtime!, new FakeTimeProvider(_now.AddHours(2))).ClaimPushJobsAsync(organization, 10).ConfigureAwait(true));

        Assert.True(await store.ProcessDueAsync(organization, _now.AddHours(2)).ConfigureAwait(true));

        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM notification_outbox").ConfigureAwait(true));
    }

    [Fact]
    public async Task Retention_DeletesWhatHasBeenOverLongEnough_WithItsConfirmations()
    {
        (OrganizationId organization, MemberId author) = await this.SeedOrganizationAsync().ConfigureAwait(true);
        PostgresAnnouncementStore store = this.Store();
        Assert.Equal(OpStatus.Ok, await store.CreateAsync(organization, author, this.Draft(0, 1), _now).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await store.CreateAsync(organization, author, this.Draft(0, 100), _now).ConfigureAwait(true));
        foreach (MemberAnnouncement announcement in await store.ListActiveAsync(organization, author, _now).ConfigureAwait(true))
        {
            Assert.Equal((OpStatus.Ok, true), await store.DismissAsync(organization, author, announcement.Id, _now).ConfigureAwait(true));
        }

        PostgresRetentionStore retention = new(_runtime!);

        Assert.Equal(0, await retention.PurgeAnnouncementsAsync(organization, _now.AddMinutes(30), 100).ConfigureAwait(true));
        Assert.Equal(1, await retention.PurgeAnnouncementsAsync(organization, _now.AddHours(2), 100).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM announcement").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM announcement_receipt").ConfigureAwait(true));
    }

    private PostgresAnnouncementStore Store() => new(_runtime!);

    // Asks the server again and again whether the other statement is waiting for a lock; each question is a round trip.
    private async Task UntilBlockedAsync(Task other)
    {
        System.Diagnostics.Stopwatch waited = System.Diagnostics.Stopwatch.StartNew();
        while (await this.ScalarAsync("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'").ConfigureAwait(false) == 0)
        {
            Assert.False(other.IsCompleted);
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "The statement never waited for the row.");
        }
    }

    private AnnouncementDraft Draft(int startHours, int endHours, AnnouncementLevel level = AnnouncementLevel.Normal)
        => new(Secret, Secret, level, _now.AddHours(startHours), _now.AddHours(endHours));

    private async Task<(OrganizationId Organization, MemberId Member)> SeedOrganizationAsync()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', 'a-{organization.Value:N}', 'School', 1)").ConfigureAwait(false);
        return (organization, await this.SeedMemberAsync(organization).ConfigureAwait(false));
    }

    private async Task<MemberId> SeedMemberAsync(OrganizationId organization, int devices = 0, int status = 2, bool erased = false)
    {
        MemberId member = MemberId.NewVersion7();
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, organization_role, status, erased_at) VALUES ('{organization.Value}', '{member.Value}', 'Member', 1, {status}, {(erased ? "now()" : "NULL")})").ConfigureAwait(false);
        for (int i = 0; i < devices; i++)
        {
            Guid session = Guid.CreateVersion7();
            await this.ExecAsync($"INSERT INTO device_session (organization_id, id, member_id, device_id, device_name, token_hash, idle_expires_at, absolute_expires_at) VALUES ('{organization.Value}', '{session}', '{member.Value}', gen_random_uuid(), 'Phone', decode(replace('{session}', '-', ''), 'hex'), now() + interval '1 day', now() + interval '30 days')").ConfigureAwait(false);
            await this.ExecAsync($"INSERT INTO push_device (organization_id, id, member_id, device_session_id, provider, platform, token) VALUES ('{organization.Value}', '{Guid.CreateVersion7()}', '{member.Value}', '{session}', 1, 1, 'tok-{session:N}')").ConfigureAwait(false);
        }

        return member;
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<long> ScalarAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        return Convert.ToInt64(await command.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }
}
