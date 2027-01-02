// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nalix.Abstractions.Security;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.StaffRecords;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.StaffRecords;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Infrastructure.Persistence.Identity.Roles;
using Nx.Infrastructure.Persistence.Identity.StaffRecords;
using Nx.Server.TestDoubles;
using Xunit;
using Xunit.Abstractions;

namespace Nx.Application.Tests.Identity.StaffRecords;

/// <summary>Reminders of what is due on staff records, on PostgreSQL through the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class StaffReminderIntegrationTests : IAsyncLifetime
{
    private const string HrRead = "staff.record.read";
    private const string HrManage = "staff.record.manage";
    private const string HrReveal = "staff.record.reveal";

    private static readonly DateOnly s_today = new(2026, 6, 15);

    private readonly PostgresTestDatabase _postgres = new();
    private readonly Clock _time = new(Noon(s_today));
    private readonly ITestOutputHelper _output;

    private NpgsqlDataSource _admin = null!;
    private NpgsqlDataSource _runtime = null!;

    public StaffReminderIntegrationTests(ITestOutputHelper output) => _output = output;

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
        _runtime = PostgresDataSourceFactory.Create(new NpgsqlConnectionStringBuilder(adminConnectionString)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
        }.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        await _runtime.DisposeAsync().ConfigureAwait(false);
        await _admin.DisposeAsync().ConfigureAwait(false);
        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    // Signed, expiry, type, and the days before the expiry from which it is told.
    [Theory]
    [InlineData("2025-07-01", "2026-07-01", StaffContractType.FixedTerm, 30)]
    [InlineData("2026-06-01", "2026-07-01", StaffContractType.FixedTerm, 7)]
    [InlineData("2026-05-02", "2026-07-01", StaffContractType.Probation, 7)]
    [InlineData("2026-06-25", "2026-07-01", StaffContractType.Probation, 1)]
    [InlineData("2026-06-29", "2026-07-01", StaffContractType.Other, 1)]
    public async Task AContract_IsDueFromItsLead_UntilSomethingChanges(string signedOn, string expiry, StaffContractType type, int lead)
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization, "Người A").ConfigureAwait(true);
        _ = await this.ContractAsync(organization, record, type, signedOn, expiry).ConfigureAwait(true);
        DateOnly due = Date(expiry);

        Assert.Empty(await this.DueAsync(organization, due.AddDays(-lead - 1)).ConfigureAwait(true));
        foreach (DateOnly day in new[] { due.AddDays(-lead), due, due.AddDays(1), due.AddDays(400) })
        {
            StaffReminderItem item = Assert.Single(await this.DueAsync(organization, day).ConfigureAwait(true));
            Assert.Equal(
                (record, StaffReminderKind.Contract, type == StaffContractType.Probation, due),
                (item.Row.RecordId, item.Row.Kind, item.Row.Probation, item.Row.Due));
            StaffReminderCount count = await this.CountAsync(organization, StaffReminderKind.Contract).ConfigureAwait(true);
            Assert.Equal((1, day > due ? 1 : 0, 0), (count.Due, count.Over, count.Hidden));
        }
    }

    [Fact]
    public async Task APaper_IsDueThirtyDaysAhead_WhateverItsKind_AndNotForSomebodyWhoLeft()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization, "Người A").ConfigureAwait(true);
        Guid leaving = await this.RecordAsync(organization, "Người B").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE staff_record SET paper_expiry = date '2026-08-01' WHERE id IN ('{record}', '{leaving}')").ConfigureAwait(true);
        // The last day of work is in July: from that day on the person has left.
        await this.ExecAsync($"UPDATE staff_record SET leaving_date = date '2026-07-10' WHERE id = '{leaving}'").ConfigureAwait(true);
        _ = await this.ContractAsync(organization, leaving, StaffContractType.FixedTerm, "2025-07-10", "2026-07-12").ConfigureAwait(true);
        DateOnly due = new(2026, 8, 1);

        Assert.DoesNotContain(await this.DueAsync(organization, due.AddDays(-31)).ConfigureAwait(true), i => i.Row.RecordId == record);
        Assert.Equal(
            [(record, StaffReminderKind.Paper), (leaving, StaffReminderKind.Contract), (leaving, StaffReminderKind.Paper)],
            Sorted(await this.DueAsync(organization, new DateOnly(2026, 7, 9)).ConfigureAwait(true)));
        foreach (DateOnly day in new[] { due.AddDays(-30), due, due.AddDays(1) })
        {
            IReadOnlyList<StaffReminderItem> items = await this.DueAsync(organization, day).ConfigureAwait(true);
            StaffReminderItem item = Assert.Single(items, i => i.Row.RecordId == record);
            Assert.Equal((StaffReminderKind.Paper, due), (item.Row.Kind, item.Row.Due));
            // The other one is told until the leaving date, and nothing of them from then on.
            Assert.Equal(day < new DateOnly(2026, 7, 10) ? 3 : 1, items.Count);
        }
    }

    [Fact]
    public async Task TheContractThatCounts_IsTheOneSignedLast_AnnexesAside()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Guid twoOnOneDay = await this.RecordAsync(organization, "Người A").ConfigureAwait(true);
        _ = await this.ContractAsync(organization, twoOnOneDay, StaffContractType.FixedTerm, "2025-06-20", "2026-06-20").ConfigureAwait(true);
        _ = await this.ContractAsync(organization, twoOnOneDay, StaffContractType.FixedTerm, "2025-06-20", "2026-07-10").ConfigureAwait(true);
        Guid withoutExpiry = await this.RecordAsync(organization, "Người B").ConfigureAwait(true);
        _ = await this.ContractAsync(organization, withoutExpiry, StaffContractType.FixedTerm, "2025-06-20", "2026-06-20").ConfigureAwait(true);
        _ = await this.ContractAsync(organization, withoutExpiry, StaffContractType.Indefinite, "2025-06-20", null).ConfigureAwait(true);
        Guid annexed = await this.RecordAsync(organization, "Người C").ConfigureAwait(true);
        Guid contract = await this.ContractAsync(organization, annexed, StaffContractType.FixedTerm, "2025-06-18", "2026-06-18").ConfigureAwait(true);
        await this.ExecAsync(
            $"""
            INSERT INTO staff_contract (organization_id, record_id, id, contract_id, contract_type, number, signing_date)
            VALUES ('{organization.Id.Value}', '{annexed}', gen_random_uuid(), '{contract}', 0, 'PL', date '2026-01-01')
            """).ConfigureAwait(true);

        IReadOnlyList<StaffReminderItem> due = await this.DueAsync(organization, s_today).ConfigureAwait(true);

        Assert.Equal(
            [(annexed, new DateOnly(2026, 6, 18)), (twoOnOneDay, new DateOnly(2026, 7, 10))],
            due.Select(static i => (i.Row.RecordId, i.Row.Due)));
    }

    // Leaving date, term, the last day of the term: the day after it is the first on which the record may be deleted.
    [Theory]
    [InlineData("2026-01-31", 1, "2026-02-28")]
    [InlineData("2025-08-31", 6, "2026-02-28")]
    [InlineData("2023-02-28", 12, "2024-02-28")]
    [InlineData("2024-02-29", 12, "2025-02-28")]
    [InlineData("2025-03-15", 12, "2026-03-15")]
    public async Task ATermThatIsOver_IsListedExactlyWhenTheRecordMayBeDeletedForIt(string leaving, int months, string last)
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        await this.TermAsync(organization, months).ConfigureAwait(true);
        DateOnly end = Date(last);

        foreach (DateOnly day in new[] { end.AddDays(-1), end, end.AddDays(1), end.AddDays(2) })
        {
            // A record of its own for each day: the deletion takes it.
            Guid record = await this.LeftAsync(organization, "Người A", leaving).ConfigureAwait(true);
            IReadOnlyList<StaffReminderItem> due = await this.DueAsync(organization, day).ConfigureAwait(true);
            bool listed = due.Any(i => i.Row.RecordId == record);
            if (listed)
            {
                Assert.Equal((StaffReminderKind.Retention, end.AddDays(1)), (due.Single(i => i.Row.RecordId == record).Row.Kind, due[0].Row.Due));
            }

            long version = await this.ScalarAsync<long>($"SELECT version FROM staff_record WHERE id = '{record}'").ConfigureAwait(true);
            OpStatus deleted = await this.Service().DeleteAsync(Caller(organization, "owner"), record, version).ConfigureAwait(true);

            Assert.Equal(day > end, listed);
            Assert.Equal(listed ? OpStatus.Ok : OpStatus.Conflict, deleted);
            await this.ExecAsync($"DELETE FROM staff_record WHERE id = '{record}'").ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task WithoutATermOrUnderALegalHold_NoTermIsTold_AndTheCountsSayWhy()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        // Nobody has left: nothing to say, with a term or without.
        _ = await this.RecordAsync(organization, "Người Đang Làm").ConfigureAwait(true);
        Assert.Equal(StaffReminderSilence.None, (await this.CountsAsync(organization).ConfigureAwait(true)).Silence);

        _ = await this.LeftAsync(organization, "Người A", "2025-01-10").ConfigureAwait(true);
        Assert.Equal(StaffReminderSilence.NoTerm, (await this.CountsAsync(organization).ConfigureAwait(true)).Silence);
        Assert.Empty(await this.DueAsync(organization, s_today).ConfigureAwait(true));

        await this.TermAsync(organization, 24).ConfigureAwait(true);
        Assert.Equal(StaffReminderSilence.None, (await this.CountsAsync(organization).ConfigureAwait(true)).Silence);
        Assert.Empty(await this.DueAsync(organization, s_today).ConfigureAwait(true));

        // A shorter term tells it at once.
        await this.TermAsync(organization, 6).ConfigureAwait(true);
        _ = Assert.Single(await this.DueAsync(organization, s_today).ConfigureAwait(true));

        await this.ExecAsync($"UPDATE organization SET legal_hold = true WHERE id = '{organization.Id.Value}'").ConfigureAwait(true);
        Assert.Equal(StaffReminderSilence.LegalHold, (await this.CountsAsync(organization).ConfigureAwait(true)).Silence);
        Assert.Empty(await this.DueAsync(organization, s_today).ConfigureAwait(true));
        Assert.Equal(0, (await this.CountAsync(organization, StaffReminderKind.Retention).ConfigureAwait(true)).Due);

        await this.ExecAsync($"UPDATE organization SET legal_hold = false WHERE id = '{organization.Id.Value}'").ConfigureAwait(true);
        _ = Assert.Single(await this.DueAsync(organization, s_today).ConfigureAwait(true));
        StaffReminderCount count = await this.CountAsync(organization, StaffReminderKind.Retention).ConfigureAwait(true);
        Assert.Equal((1, 1), (count.Due, count.Over));
    }

    [Fact]
    public async Task Hiding_ComesBackBeforeItIsTooLate_AndSomethingOverAfterNinetyDays()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization, "Tên Bí Mật").ConfigureAwait(true);
        DateOnly due = s_today.AddDays(20);
        await this.ExecAsync($"UPDATE staff_record SET paper_expiry = date '{Iso(due)}' WHERE id = '{record}'").ConfigureAwait(true);
        RequestContext owner = Caller(organization, "owner");
        StaffRecordService service = this.Service();

        StaffReminderItem shown = Assert.Single(await this.DueAsync(organization, s_today).ConfigureAwait(true));
        Assert.Equal(due.AddDays(-7), shown.ReturnsOn);
        Assert.Equal(OpStatus.Stale, await this.HideAsync(organization, record, StaffReminderKind.Paper, due.AddDays(1)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Stale, await this.HideAsync(organization, record, StaffReminderKind.Contract, due).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await this.HideAsync(organization, Guid.CreateVersion7(), StaffReminderKind.Paper, due).ConfigureAwait(true));
        Assert.Equal(0L, await this.HiddenRowsAsync().ConfigureAwait(true));
        Assert.Equal(0L, await this.AuditsAsync().ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await this.HideAsync(organization, record, StaffReminderKind.Paper, due).ConfigureAwait(true));
        Assert.Empty(await this.DueAsync(organization, s_today).ConfigureAwait(true));
        StaffReminderItem hidden = Assert.Single(await this.DueAsync(organization, s_today, hiddenOnly: true).ConfigureAwait(true));
        Assert.Equal((due.AddDays(-7), null), (hidden.Row.HiddenUntil!.Value, hidden.ReturnsOn));
        StaffReminderCount count = await this.CountAsync(organization, StaffReminderKind.Paper).ConfigureAwait(true);
        Assert.Equal((0, 1), (count.Due, count.Hidden));

        // Hiding what is hidden changes nothing, the day of return included.
        _time.Set(Noon(s_today.AddDays(1)));
        Assert.Equal(OpStatus.Ok, await this.HideAsync(organization, record, StaffReminderKind.Paper, due).ConfigureAwait(true));
        Assert.Equal(1L, await this.AuditsAsync().ConfigureAwait(true));

        // It is back on the day of return, and from then on cannot be hidden.
        _ = Assert.Single(await this.DueAsync(organization, due.AddDays(-7)).ConfigureAwait(true));
        foreach (DateOnly day in new[] { due.AddDays(-7), due })
        {
            _time.Set(Noon(day));
            Assert.Null(Assert.Single(await this.DueAsync(organization, day).ConfigureAwait(true)).ReturnsOn);
            Assert.Equal(OpStatus.Conflict, await this.HideAsync(organization, record, StaffReminderKind.Paper, due).ConfigureAwait(true));
        }

        // Over: ninety days, however often.
        DateOnly over = due.AddDays(1);
        _time.Set(Noon(over));
        Assert.Equal(over.AddDays(90), Assert.Single(await this.DueAsync(organization, over).ConfigureAwait(true)).ReturnsOn);
        Assert.Equal(OpStatus.Ok, await this.HideAsync(organization, record, StaffReminderKind.Paper, due).ConfigureAwait(true));
        Assert.Equal(over.AddDays(90), Assert.Single(await this.DueAsync(organization, over, hiddenOnly: true).ConfigureAwait(true)).Row.HiddenUntil);
        Assert.Empty(await this.DueAsync(organization, over.AddDays(89)).ConfigureAwait(true));
        _ = Assert.Single(await this.DueAsync(organization, over.AddDays(90)).ConfigureAwait(true));

        // Taking back.
        _time.Set(Noon(over));
        Assert.Equal(OpStatus.Ok, await this.ShowAsync(organization, record, StaffReminderKind.Paper, due).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await this.ShowAsync(organization, record, StaffReminderKind.Paper, due).ConfigureAwait(true));
        _ = Assert.Single(await this.DueAsync(organization, over).ConfigureAwait(true));
        Assert.Equal(3L, await this.AuditsAsync().ConfigureAwait(true));

        // The audit names the record as its target and the kind; no member and no name.
        string audit = await this.ScalarAsync<string>(
            $"""
            SELECT string_agg(concat_ws('|', target_kind, target_id, target_member_id IS NULL, detail_json::text), ';' ORDER BY id)
            FROM audit_log WHERE action = {(int)AuditAction.StaffReminderChanged}
            """).ConfigureAwait(true);
        Assert.Contains($"14|{record}|t|", audit, StringComparison.Ordinal);
        Assert.Contains("\"reminder\": \"paper\"", audit, StringComparison.Ordinal);
        Assert.Contains($"\"hiddenUntil\": {StaffRecordPolicy.ToWireDate(due.AddDays(-7))}", audit, StringComparison.Ordinal);
        Assert.Contains("\"change\": \"shown\"", audit, StringComparison.Ordinal);
        Assert.DoesNotContain("Bí Mật", audit, StringComparison.Ordinal);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT version FROM staff_record WHERE id = '{record}'").ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, (await service.GetAsync(owner, record).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task ANewDate_AnotherLeavingDate_OrAnotherTerm_BringsAHiddenReminderBack()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        await this.TermAsync(organization, 6).ConfigureAwait(true);
        Guid worker = await this.RecordAsync(organization, "Người A").ConfigureAwait(true);
        _ = await this.ContractAsync(organization, worker, StaffContractType.FixedTerm, "2025-06-25", "2026-06-25").ConfigureAwait(true);
        Guid gone = await this.LeftAsync(organization, "Người B", "2025-03-01").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.HideAsync(organization, worker, StaffReminderKind.Contract, new DateOnly(2026, 6, 25)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await this.HideAsync(organization, gone, StaffReminderKind.Retention, new DateOnly(2025, 9, 2)).ConfigureAwait(true));
        Assert.Empty(await this.DueAsync(organization, s_today).ConfigureAwait(true));

        await this.ExecAsync($"UPDATE staff_contract SET expiry = date '2026-06-26' WHERE record_id = '{worker}'").ConfigureAwait(true);
        Assert.Equal(worker, Assert.Single(await this.DueAsync(organization, s_today).ConfigureAwait(true)).Row.RecordId);

        await this.ExecAsync($"UPDATE staff_record SET leaving_date = date '2025-03-02' WHERE id = '{gone}'").ConfigureAwait(true);
        Assert.Contains(await this.DueAsync(organization, s_today).ConfigureAwait(true), i => i.Row.RecordId == gone);

        await this.ExecAsync($"UPDATE staff_record SET leaving_date = date '2025-03-01' WHERE id = '{gone}'").ConfigureAwait(true);
        Assert.DoesNotContain(await this.DueAsync(organization, s_today).ConfigureAwait(true), i => i.Row.RecordId == gone);
        await this.TermAsync(organization, 7).ConfigureAwait(true);
        Assert.Contains(await this.DueAsync(organization, s_today).ConfigureAwait(true), i => i.Row.RecordId == gone);
    }

    [Fact]
    public async Task Counts_EqualWhatPagingTheListFinds_AndNothingOfAnotherOrganization()
    {
        Organization a = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Organization b = await this.SeedOrganizationAsync().ConfigureAwait(true);
        await this.BulkAsync(a, 600).ConfigureAwait(true);
        await this.BulkAsync(b, 40).ConfigureAwait(true);
        await this.TermAsync(a, 6).ConfigureAwait(true);
        await this.TermAsync(b, 6).ConfigureAwait(true);

        // Some of each kind hidden, through the service.
        IReadOnlyList<StaffReminderItem> before = await this.DueAsync(a, s_today).ConfigureAwait(true);
        foreach (StaffReminderItem item in before.Where(static i => i.ReturnsOn is not null).Where(static (_, n) => n % 3 == 0))
        {
            Assert.Equal(OpStatus.Ok, await this.HideAsync(a, item.Row.RecordId, item.Row.Kind, item.Row.Due).ConfigureAwait(true));
        }

        StaffReminderCounts counts = await this.CountsAsync(a).ConfigureAwait(true);
        HashSet<Guid> ours = await this.RecordIdsAsync(a).ConfigureAwait(true);
        foreach (StaffReminderCount count in counts.Kinds)
        {
            IReadOnlyList<StaffReminderItem> open = await this.DueAsync(a, s_today, kind: count.Kind).ConfigureAwait(true);
            IReadOnlyList<StaffReminderItem> hidden = await this.DueAsync(a, s_today, hiddenOnly: true, kind: count.Kind).ConfigureAwait(true);

            Assert.Equal((count.Due, count.Hidden), (open.Count, hidden.Count));
            Assert.Equal(count.Over, open.Count(i => i.Row.Kind == StaffReminderKind.Retention || i.Row.Due < s_today));
            Assert.True(count.Due > 50 && count.Hidden > 0, count.ToString());
            Assert.Equal(open.Count, open.Select(static i => i.Row.RecordId).Distinct().Count());
            Assert.Equal(open.OrderBy(static i => i.Row.Due).Select(static i => i.Row.Due), open.Select(static i => i.Row.Due));
            Assert.All(open.Concat(hidden), i => Assert.Contains(i.Row.RecordId, ours));
        }

        // Another organization's record is not there to hide.
        StaffReminderItem theirs = (await this.DueAsync(b, s_today).ConfigureAwait(true))[0];
        Assert.Equal(OpStatus.NotFound, await this.HideAsync(a, theirs.Row.RecordId, theirs.Row.Kind, theirs.Row.Due).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM staff_record_reminder WHERE organization_id = '{b.Id.Value}'").ConfigureAwait(true));
    }

    [Fact]
    public async Task AHiddenReminder_GoesWithItsRecord_AlsoWhenTwoRecordsBecomeOne()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        await this.TermAsync(organization, 6).ConfigureAwait(true);
        RequestContext owner = Caller(organization, "owner");

        Guid gone = await this.LeftAsync(organization, "Người A", "2025-03-01").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.HideAsync(organization, gone, StaffReminderKind.Retention, new DateOnly(2025, 9, 2)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await this.Service().DeleteAsync(owner, gone, 1).ConfigureAwait(true));
        Assert.Equal(0L, await this.HiddenRowsAsync().ConfigureAwait(true));

        DateOnly due = s_today.AddDays(20);
        Guid stays = await this.RecordAsync(organization, "Người B").ConfigureAwait(true);
        Guid empty = await this.RecordAsync(organization, "Người B").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE staff_record SET paper_expiry = date '{Iso(due)}' WHERE id IN ('{stays}', '{empty}')").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.HideAsync(organization, stays, StaffReminderKind.Paper, due).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await this.HideAsync(organization, empty, StaffReminderKind.Paper, due).ConfigureAwait(true));
        // Emptied, so that it counts as made by mistake with nothing in it.
        await this.ExecAsync($"UPDATE staff_record SET paper_expiry = NULL WHERE id = '{empty}'").ConfigureAwait(true);

        (OpStatus merged, Guid kept) = await this.Service().MergeAsync(owner, stays, 1, empty, 1).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, stays), (merged, kept));
        Assert.Equal(stays, await this.ScalarAsync<Guid>("SELECT record_id FROM staff_record_reminder").ConfigureAwait(true));
        Assert.Equal(1L, await this.HiddenRowsAsync().ConfigureAwait(true));
    }

    [Theory]
    [InlineData("owner", true, true, true)]
    [InlineData("admin", false, false, false)]
    [InlineData("member", false, false, false)]
    [InlineData(HrRead, true, false, false)]
    [InlineData(HrRead + " " + HrManage, true, true, false)]
    [InlineData("admin " + HrRead + " " + HrManage, true, true, true)]
    [InlineData(HrManage + " " + HrReveal, false, false, false)]
    public async Task WhoMayReadHideAndShow(string who, bool reads, bool manages, bool decides)
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        await this.TermAsync(organization, 6).ConfigureAwait(true);
        Guid worker = await this.RecordAsync(organization, "Người A").ConfigureAwait(true);
        DateOnly due = s_today.AddDays(20);
        await this.ExecAsync($"UPDATE staff_record SET paper_expiry = date '{Iso(due)}' WHERE id = '{worker}'").ConfigureAwait(true);
        Guid gone = await this.LeftAsync(organization, "Người B", "2025-03-01").ConfigureAwait(true);
        ArgumentNullException.ThrowIfNull(who);
        RequestContext caller = Caller(organization, who.Split(' '));

        Assert.Equal(reads ? OpStatus.Ok : OpStatus.Forbidden, (await this.Reminders().CountRemindersAsync(caller).ConfigureAwait(true)).Status);
        StaffReminderListOutcome list = await this.Reminders().ListRemindersAsync(caller, Query()).ConfigureAwait(true);
        Assert.Equal(reads ? OpStatus.Ok : OpStatus.Forbidden, list.Status);
        if (reads)
        {
            Assert.Equal(
                [(gone, false, decides), (worker, false, manages)],
                list.Rows.Select(static i => (i.Row.RecordId, i.Row.HiddenUntil is not null, i.ReturnsOn is not null)));
        }

        int paper = StaffRecordPolicy.ToWireDate(due);
        int term = StaffRecordPolicy.ToWireDate(new DateOnly(2025, 9, 2));
        foreach (bool hidden in new[] { true, false })
        {
            Assert.Equal(
                manages ? OpStatus.Ok : OpStatus.Forbidden,
                await this.Reminders().SetReminderHiddenAsync(caller, worker, StaffReminderKind.Paper, paper, hidden).ConfigureAwait(true));
            Assert.Equal(
                decides ? OpStatus.Ok : OpStatus.Forbidden,
                await this.Reminders().SetReminderHiddenAsync(caller, gone, StaffReminderKind.Retention, term, hidden).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Plans_WithFiveThousandRecords()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        await this.BulkAsync(organization, 5_000).ConfigureAwait(true);
        await this.TermAsync(organization, 6).ConfigureAwait(true);
        await this.ExecAsync("ANALYZE").ConfigureAwait(true);

        foreach ((string name, string sql) in new[]
        {
            ("counts", Sql("CountReminders", organization)),
            ("first page", Sql("ListReminders", organization)),
        })
        {
            StringBuilder plan = new();
            NpgsqlConnection connection = await _runtime.OpenConnectionAsync().ConfigureAwait(true);
            await using ConfiguredAsyncDisposable connectionLease = connection.ConfigureAwait(true);
            NpgsqlTransaction transaction = await connection.BeginTransactionAsync().ConfigureAwait(true);
            await using ConfiguredAsyncDisposable transactionLease = transaction.ConfigureAwait(true);
            using (NpgsqlCommand pin = new($"SELECT set_config('nx.organization_id', '{organization.Id.Value}', true)", connection, transaction))
            {
                _ = await pin.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            using NpgsqlCommand explain = new("EXPLAIN (ANALYZE, BUFFERS) " + sql, connection, transaction);
            NpgsqlDataReader reader = await explain.ExecuteReaderAsync().ConfigureAwait(true);
            await using ConfiguredAsyncDisposable readerLease = reader.ConfigureAwait(true);
            while (await reader.ReadAsync().ConfigureAwait(true))
            {
                _ = plan.AppendLine(reader.GetString(0));
            }

            Assert.Contains("Execution Time", plan.ToString(), StringComparison.Ordinal);
            _output.WriteLine("== " + name);
            _output.WriteLine(plan.ToString());
        }
    }

    // The statement with its parameters written in, so that EXPLAIN takes it as sent.
    private static string Sql(string name, Organization organization)
    {
        Type statements = typeof(PostgresStaffRecordStore).Assembly.GetType("Nx.Infrastructure.Persistence.Identity.StaffRecords.StaffRecordSql", throwOnError: true)!;
        string sql = (string)statements
            .GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .GetRawConstantValue()!;
        string[] values =
        [
            $"'{organization.Id.Value}'::uuid", $"date '{Iso(s_today)}'", "0", "false", "NULL", "NULL", "NULL", "51",
        ];
        for (int i = values.Length; i > 0; i--)
        {
            sql = sql.Replace("$" + i.ToString(CultureInfo.InvariantCulture), values[i - 1], StringComparison.Ordinal);
        }

        return sql;
    }

    private static DateTimeOffset Noon(DateOnly day) => new(day, new TimeOnly(12, 0), TimeSpan.Zero);

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static StaffReminderQuery Query(bool hiddenOnly = false, StaffReminderKind kind = StaffReminderKind.NotGiven)
        => new(kind, hiddenOnly, 0, Guid.Empty, StaffReminderKind.NotGiven);

    private static List<(Guid, StaffReminderKind)> Sorted(IEnumerable<StaffReminderItem> items)
        => [.. items.Select(static i => (i.Row.RecordId, i.Row.Kind)).OrderBy(static i => i.RecordId).ThenBy(static i => i.Kind)];

    private static RequestContext Caller(Organization organization, params string[] who)
    {
        IReadOnlyList<OrganizationRoleDefinition> system = SystemRoleCatalog.CreateSystemRoles(organization.Id, DateTimeOffset.UnixEpoch);
        List<OrganizationRoleDefinition> held = [.. system.Where(r => who.Contains(r.Slug))];
        string[] permissions = [.. who.Where(static w => w.Contains('.', StringComparison.Ordinal))];
        if (permissions.Length > 0)
        {
            held.Add(new OrganizationRoleDefinition
            {
                Id = RoleId.NewVersion7(),
                OrganizationId = organization.Id,
                Slug = "custom",
                DisplayName = "Custom",
                Priority = 100,
                AuthorityTier = PermissionLevel.USER,
                Permissions = [.. permissions],
                CreatedAt = DateTimeOffset.UnixEpoch,
            });
        }

        return new RequestContext(
            organization.Id,
            new MemberId(organization.Actor),
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            default,
            EffectivePermissionSet.FromDefinitions(held),
            0,
            1,
            System.Threading.CancellationToken.None);
    }

    private StaffReminderService Reminders()
        => new(new PostgresStaffReminderStore(_runtime), _time);

    private StaffRecordService Service()
        => new(
            new PostgresStaffRecordStore(_runtime),
            null,
            new MemberProvisioning(new PostgresMemberDirectory(_runtime), new PostgresOrganizationRoleStore(_runtime), new PostgresOrganizationStore(_runtime), _time),
            _time,
            NullLogger<StaffRecordService>.Instance);

    // Every page of what is due on a day, as the owner reads it; the clock stays on that day.
    private async Task<IReadOnlyList<StaffReminderItem>> DueAsync(
        Organization organization,
        DateOnly day,
        bool hiddenOnly = false,
        StaffReminderKind kind = StaffReminderKind.NotGiven)
    {
        _time.Set(Noon(day));
        List<StaffReminderItem> items = [];
        StaffReminderQuery query = Query(hiddenOnly, kind);
        while (true)
        {
            StaffReminderListOutcome page = await this.Reminders().ListRemindersAsync(Caller(organization, "owner"), query).ConfigureAwait(false);
            Assert.Equal((OpStatus.Ok, day), (page.Status, page.Today));
            items.AddRange(page.Rows);
            if (!page.HasMore)
            {
                break;
            }

            Assert.Equal(StaffRecordPolicy.PageSize, page.Rows.Count);
            StaffReminderRow last = page.Rows[^1].Row;
            query = query with { AfterDueDate = StaffRecordPolicy.ToWireDate(last.Due), AfterRecordId = last.RecordId, AfterKind = last.Kind };
        }

        return items;
    }

    private async Task<StaffReminderCounts> CountsAsync(Organization organization)
    {
        (OpStatus status, _, StaffReminderCounts? counts) = await this.Reminders().CountRemindersAsync(Caller(organization, "owner")).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, status);
        return counts!;
    }

    // The counts on the day the clock shows.
    private async Task<StaffReminderCount> CountAsync(Organization organization, StaffReminderKind kind)
        => (await this.CountsAsync(organization).ConfigureAwait(false)).Kinds.Single(c => c.Kind == kind);

    private Task<OpStatus> HideAsync(Organization organization, Guid record, StaffReminderKind kind, DateOnly due)
        => this.Reminders().SetReminderHiddenAsync(Caller(organization, "owner"), record, kind, StaffRecordPolicy.ToWireDate(due), hidden: true);

    private Task<OpStatus> ShowAsync(Organization organization, Guid record, StaffReminderKind kind, DateOnly due)
        => this.Reminders().SetReminderHiddenAsync(Caller(organization, "owner"), record, kind, StaffRecordPolicy.ToWireDate(due), hidden: false);

    private async Task<Organization> SeedOrganizationAsync()
    {
        OrganizationId id = OrganizationId.NewVersion7();
        Organization organization = new(id, Guid.CreateVersion7());
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{id.Value}', 'o-{id.Value:N}', 'Organization', 1)").ConfigureAwait(false);
        await new PostgresOrganizationRoleStore(_runtime)
            .EnsureSystemRolesSeededAsync(id, SystemRoleCatalog.CreateSystemRoles(id, _time.GetUtcNow()))
            .ConfigureAwait(false);
        await this.ExecAsync(
            $"""
            INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status)
            VALUES ('{id.Value}', '{organization.Actor}', 'Quản trị', 'chu@example.test', 1, {(int)MemberStatus.Active})
            """).ConfigureAwait(false);
        return organization;
    }

    private async Task<Guid> RecordAsync(Organization organization, string name)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO staff_record (organization_id, id, name, created_at, updated_at)
            VALUES ('{organization.Id.Value}', '{id}', '{name}', now(), now())
            """).ConfigureAwait(false);
        return id;
    }

    private async Task<Guid> LeftAsync(Organization organization, string name, string leaving)
    {
        Guid id = await this.RecordAsync(organization, name).ConfigureAwait(false);
        await this.ExecAsync($"UPDATE staff_record SET leaving_date = date '{leaving}', removable_as_mistake = false WHERE id = '{id}'").ConfigureAwait(false);
        return id;
    }

    private async Task<Guid> ContractAsync(Organization organization, Guid record, StaffContractType type, string signedOn, string? expiry)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO staff_contract (organization_id, record_id, id, contract_type, number, signing_date, expiry)
            VALUES ('{organization.Id.Value}', '{record}', '{id}', {(int)type}, 'HD', date '{signedOn}', {(expiry is null ? "NULL" : "date '" + expiry + "'")})
            """).ConfigureAwait(false);
        return id;
    }

    private Task TermAsync(Organization organization, int months)
        => this.ExecAsync(
            $"""
            INSERT INTO staff_retention (organization_id, months) VALUES ('{organization.Id.Value}', {months})
            ON CONFLICT (organization_id) DO UPDATE SET months = EXCLUDED.months
            """);

    // A third each: a contract that is due, a paper that is due or over, and somebody who left long ago.
    private Task BulkAsync(Organization organization, int count)
        => this.ExecAsync(
            $"""
            INSERT INTO staff_record (organization_id, id, name, paper_expiry, leaving_date, removable_as_mistake, created_at, updated_at)
            SELECT '{organization.Id.Value}', gen_random_uuid(), 'Person ' || g,
                   CASE WHEN g % 3 = 1 THEN date '{Iso(s_today)}' + (g % 50 - 20) END,
                   CASE WHEN g % 3 = 2 THEN date '2024-01-01' + (g % 90) END,
                   g % 3 <> 2, now(), now()
            FROM generate_series(1, {count}) g;
            INSERT INTO staff_contract (organization_id, record_id, id, contract_type, number, signing_date, expiry)
            SELECT organization_id, id, gen_random_uuid(), 2, 'C', date '2025-06-01', date '{Iso(s_today)}' + (substr(name, 8)::int % 40 - 10)
            FROM staff_record WHERE organization_id = '{organization.Id.Value}' AND substr(name, 8)::int % 3 = 0;
            """);

    private async Task<HashSet<Guid>> RecordIdsAsync(Organization organization)
    {
        using NpgsqlCommand command = _admin.CreateCommand($"SELECT id FROM staff_record WHERE organization_id = '{organization.Id.Value}'");
        NpgsqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        await using ConfiguredAsyncDisposable readerLease = reader.ConfigureAwait(false);
        HashSet<Guid> ids = [];
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            _ = ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    private Task<long> HiddenRowsAsync() => this.ScalarAsync<long>("SELECT count(*) FROM staff_record_reminder");

    private Task<long> AuditsAsync()
        => this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE action = {(int)AuditAction.StaffReminderChanged}");

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _admin.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        using NpgsqlCommand command = _admin.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private sealed record Organization(OrganizationId Id, Guid Actor);

    // The days are read in any order, so the clock goes back too.
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Set(DateTimeOffset value) => _now = value;
    }
}
