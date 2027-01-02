// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.StaffRecords;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Common;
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

namespace Nx.Application.Tests.Identity.Members;

/// <summary>Numbered pages of the list of people: their order, their totals and what each reader is given, on PostgreSQL.</summary>
[Trait("Category", "Integration")]
public sealed class PeoplePagingIntegrationTests : IAsyncLifetime
{
    private const string MemberRead = "organization.member.read";
    private const string MemberUpdate = "organization.member.update";
    private const string HrRead = "staff.record.read";

    private static readonly DateTimeOffset s_now = new(2026, 6, 15, 8, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private readonly FakeTimeProvider _time = new(s_now);

    private NpgsqlDataSource _admin = null!;
    private NpgsqlDataSource _runtime = null!;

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

    [Theory]
    [InlineData(PeopleSort.Name, false)]
    [InlineData(PeopleSort.Name, true)]
    [InlineData(PeopleSort.Department, false)]
    [InlineData(PeopleSort.Department, true)]
    [InlineData(PeopleSort.StartDate, false)]
    [InlineData(PeopleSort.StartDate, true)]
    [InlineData(PeopleSort.LastSignIn, false)]
    [InlineData(PeopleSort.LastSignIn, true)]
    public async Task EveryOrder_ShowsEverybodyOnceInOrder_WithEmptyValuesLastAndTheTotal(PeopleSort sort, bool descending)
    {
        Organization organization = await this.SeedCrowdAsync().ConfigureAwait(true);
        List<Person> expected = Ordered(await this.PeopleAsync(organization).ConfigureAwait(true), sort, descending);

        (List<PeopleRow> rows, List<PageTotal> totals) = await this.ByPagesAsync(Caller(organization, "owner"), Query() with { Sort = sort, Descending = descending }, 7).ConfigureAwait(true);

        Assert.Equal(expected.Select(static p => (p.RecordId, p.AccountId)), rows.Select(static r => (r.RecordId, r.AccountMemberId)));
        Assert.All(totals, t => Assert.Equal(new PageTotal(expected.Count, false), t));
    }

    [Fact]
    public async Task TheTotal_IsOfTheRowsOfEveryPage_ForEachReaderAndFilter()
    {
        Organization organization = await this.SeedCrowdAsync().ConfigureAwait(true);
        RequestContext records = Caller(organization, "owner");
        RequestContext accounts = Caller(organization, MemberRead);
        RequestContext administers = Caller(organization, MemberRead, MemberUpdate);
        Guid role = await this.ScalarAsync<Guid>($"SELECT role_id FROM member_role WHERE organization_id = '{organization.Id.Value}' LIMIT 1").ConfigureAwait(true);

        foreach ((RequestContext context, PeopleQuery query) in (ValueTuple<RequestContext, PeopleQuery>[])
        [
            (records, Query()), (records, Query("aa")), (records, Query() with { Department = " SALES " }),
            (records, Query() with { RoleId = role }), (records, Query() with { Employment = StaffEmploymentFilter.Working }),
            (records, Query() with { SignIn = PeopleSignInFilter.NotYetIn }), (records, Query() with { MissingOnly = true }),
            (accounts, Query()), (accounts, Query("bb")), (administers, Query()), (administers, Query() with { SignIn = PeopleSignInFilter.Locked }),
        ])
        {
            List<PeopleRow> all = await this.ByCursorAsync(context, query).ConfigureAwait(true);
            (List<PeopleRow> rows, List<PageTotal> totals) = await this.ByPagesAsync(context, query, 9).ConfigureAwait(true);

            Assert.NotEmpty(all);
            Assert.Equal(all.Select(static r => (r.RecordId, r.AccountMemberId)), rows.Select(static r => (r.RecordId, r.AccountMemberId)));
            Assert.All(totals, t => Assert.Equal(new PageTotal(all.Count, false), t));
        }
    }

    [Fact]
    public async Task AReaderOfAccountsOnly_IsGivenActiveAccounts_AndNothingOfAnyRecord()
    {
        Organization organization = await this.SeedCrowdAsync().ConfigureAwait(true);
        StaffRecordService service = this.Service();

        PeopleOutcome page = await service.ListPeopleAsync(Caller(organization, MemberRead), Query() with { Page = 1, Limit = 100 }).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, page.Status);
        Assert.Equal(await this.ScalarAsync<long>($"SELECT count(*) FROM member WHERE organization_id = '{organization.Id.Value}' AND status = 2").ConfigureAwait(true), page.Rows.Count);
        Assert.All(page.Rows, static r =>
        {
            Assert.Equal((Guid.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty), (r.RecordId, r.ContactEmail, r.EmployeeCode, r.Position, r.Department, r.AccountName));
            Assert.Equal((null, null, null, StaffMissingFields.None), (r.LeavingDate, r.ContractExpiry, r.StartDate, r.Missing));
        });
        Assert.Equal(StaffProtectionState.Unknown, page.Protection);
        Assert.Empty(page.Departments);

        // The name of a record is not searched for somebody who may not see records.
        PeopleOutcome byRecordName = await service.ListPeopleAsync(Caller(organization, MemberRead), Query("hoso") with { Page = 1 }).ConfigureAwait(true);
        Assert.Empty(byRecordName.Rows);
        Assert.NotEmpty((await service.ListPeopleAsync(Caller(organization, "owner"), Query("hoso") with { Page = 1 }).ConfigureAwait(true)).Rows);
    }

    [Fact]
    public async Task AskingForWhatARightDoesNotCover_IsRefused_NotIgnored()
    {
        Organization organization = await this.SeedCrowdAsync().ConfigureAwait(true);
        StaffRecordService service = this.Service();
        PeopleQuery[] aboutRecords =
        [
            Query() with { MissingOnly = true }, Query() with { ContractExpiringDays = 30 }, Query() with { RetentionOverOnly = true },
            Query() with { Employment = StaffEmploymentFilter.Working }, Query() with { Employment = StaffEmploymentFilter.Left },
            Query() with { SignIn = PeopleSignInFilter.NoSignIn }, Query() with { RecordId = Guid.CreateVersion7() },
            Query() with { AfterName = "a", AfterRecordId = Guid.CreateVersion7() }, Query() with { Page = 1, Department = "Sales" },
            Query() with { Page = 1, Sort = PeopleSort.Department }, Query() with { Page = 1, Sort = PeopleSort.StartDate },
        ];
        foreach (PeopleQuery query in aboutRecords)
        {
            Assert.Equal(OpStatus.Forbidden, (await service.ListPeopleAsync(Caller(organization, MemberRead, MemberUpdate), query).ConfigureAwait(true)).Status);
            Assert.NotEqual(OpStatus.Forbidden, (await service.ListPeopleAsync(Caller(organization, "owner"), query).ConfigureAwait(true)).Status);
        }

        Guid role = Guid.CreateVersion7();
        Assert.Equal(OpStatus.Forbidden, (await service.ListPeopleAsync(Caller(organization, MemberRead), Query() with { RoleId = role }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await service.ListPeopleAsync(Caller(organization, MemberRead, MemberUpdate), Query() with { RoleId = role }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await service.ListPeopleAsync(Caller(organization, HrRead), Query() with { RoleId = role }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await service.ListPeopleAsync(Caller(organization, MemberRead), Query() with { Page = 1, Sort = PeopleSort.LastSignIn }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await service.ListPeopleAsync(Caller(organization, HrRead), Query() with { Page = 1, Sort = PeopleSort.LastSignIn }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await service.ListPeopleAsync(Caller(organization, "organization.role.read"), Query()).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task AnotherOrganization_AddsNoRowNoTotalAndNoDepartment()
    {
        Organization a = await this.SeedCrowdAsync().ConfigureAwait(true);
        PeopleOutcome before = await this.Service().ListPeopleAsync(Caller(a, "owner"), Query() with { Page = 1, Limit = 100 }).ConfigureAwait(true);
        Organization b = await this.SeedCrowdAsync().ConfigureAwait(true);
        await this.ExecAsync($"UPDATE staff_record SET department = 'Chi nhánh khác' WHERE organization_id = '{b.Id.Value}'").ConfigureAwait(true);

        PeopleOutcome after = await this.Service().ListPeopleAsync(Caller(a, "owner"), Query() with { Page = 1, Limit = 100 }).ConfigureAwait(true);

        Assert.Equal(before.Total, after.Total);
        Assert.Equal(before.Departments, after.Departments);
        Assert.DoesNotContain("Chi nhánh khác", after.Departments);
        Assert.Equal(before.Rows.Select(static r => (r.RecordId, r.AccountMemberId)), after.Rows.Select(static r => (r.RecordId, r.AccountMemberId)));
    }

    [Fact]
    public async Task Departments_AreDistinctApartFromCaseAndOuterSpaces_MostUsedFirst_AndFilterTheList()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        foreach (string department in (string[])["Ops", "Sales", " sales ", "SALES", "Kho", "kho", string.Empty])
        {
            _ = await this.RecordAsync(organization, "aa", department: department).ConfigureAwait(true);
        }

        PeopleOutcome page = await this.Service().ListPeopleAsync(Caller(organization, "owner"), Query() with { Page = 1 }).ConfigureAwait(true);
        PeopleOutcome sales = await this.Service().ListPeopleAsync(Caller(organization, "owner"), Query() with { Page = 1, Department = "  sALes " }).ConfigureAwait(true);

        Assert.Equal(["sales", "kho", "ops"], page.Departments.Select(static d => d.ToLowerInvariant()));
        Assert.Equal(new PageTotal(3, false), sales.Total);
        Assert.Equal(3, sales.Rows.Count);
    }

    [Fact]
    public async Task ARoleFilter_KeepsOnlyGrantsThatStillHold()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Guid role = await this.ScalarAsync<Guid>($"SELECT id FROM organization_role WHERE organization_id = '{organization.Id.Value}' AND slug = '{SystemRoleCatalog.AuditorSlug}'").ConfigureAwait(true);
        Guid holds = await this.MemberAsync(organization, "aa").ConfigureAwait(true);
        Guid ended = await this.MemberAsync(organization, "bb").ConfigureAwait(true);
        _ = await this.MemberAsync(organization, "cc").ConfigureAwait(true);
        await this.ExecAsync(
            $"""
            INSERT INTO member_role (organization_id, member_id, role_id, expires_at) VALUES
            ('{organization.Id.Value}', '{holds}', '{role}', '{Stamp(s_now.AddDays(1))}'),
            ('{organization.Id.Value}', '{ended}', '{role}', '{Stamp(s_now.AddDays(-1))}')
            """).ConfigureAwait(true);

        PeopleOutcome page = await this.Service().ListPeopleAsync(Caller(organization, "owner"), Query() with { Page = 1, RoleId = role }).ConfigureAwait(true);

        Assert.Equal([holds], page.Rows.Select(static r => r.AccountMemberId));
        Assert.Equal(new PageTotal(1, false), page.Total);
    }

    [Fact]
    public async Task NamedAccounts_AreGivenInNameOrder_AndNothingElse()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Organization other = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Guid second = await this.MemberAsync(organization, "bb").ConfigureAwait(true);
        Guid first = await this.MemberAsync(organization, "aa").ConfigureAwait(true);
        _ = await this.MemberAsync(organization, "cc").ConfigureAwait(true);
        Guid locked = await this.MemberAsync(organization, "dd", MemberStatus.Disabled).ConfigureAwait(true);
        Guid foreign = await this.MemberAsync(other, "aa").ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization, "aa", first).ConfigureAwait(true);
        Guid[] asked = [locked, second, foreign, Guid.CreateVersion7(), first, first];
        StaffRecordService service = this.Service();

        PeopleOutcome owner = await service.ListPeopleAsync(Caller(organization, "owner"), Query() with { AccountIds = asked }).ConfigureAwait(true);
        PeopleOutcome reader = await service.ListPeopleAsync(Caller(organization, MemberRead), Query() with { AccountIds = asked }).ConfigureAwait(true);

        Assert.Equal([(record, first), (Guid.Empty, second), (Guid.Empty, locked)], owner.Rows.Select(static r => (r.RecordId, r.AccountMemberId)));
        Assert.Equal([(Guid.Empty, first), (Guid.Empty, second)], reader.Rows.Select(static r => (r.RecordId, r.AccountMemberId)));

        PeopleQuery named = Query() with { AccountIds = [first] };
        PeopleQuery[] besides =
        [
            named with { Search = "aa" }, named with { Page = 1 }, named with { Department = "Sales" }, named with { RoleId = Guid.CreateVersion7() },
            named with { AfterName = "a" }, named with { RecordId = record }, named with { AccountMemberId = first },
            named with { SignIn = PeopleSignInFilter.Locked }, named with { MissingOnly = true }, named with { Descending = true },
            Query() with { AccountIds = [.. Enumerable.Range(0, 101).Select(static _ => Guid.CreateVersion7())] },
        ];
        foreach (PeopleQuery query in besides)
        {
            Assert.Equal(OpStatus.Invalid, (await service.ListPeopleAsync(Caller(organization, "owner"), query).ConfigureAwait(true)).Status);
        }
    }

    [Fact]
    public async Task TheLastSignInOrder_FollowsASessionThatIsNewerThanTheMemberRow()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Guid bySession = await this.MemberAsync(organization, "aa").ConfigureAwait(true);
        Guid byRow = await this.MemberAsync(organization, "bb").ConfigureAwait(true);
        await this.ExecAsync(
            $"""
            UPDATE member SET last_seen_at = '{Stamp(s_now.AddDays(-9))}' WHERE id = '{bySession}';
            UPDATE member SET last_seen_at = '{Stamp(s_now.AddDays(-2))}' WHERE id = '{byRow}';
            INSERT INTO device_session (organization_id, id, member_id, device_id, device_name, token_hash, last_seen_at, idle_expires_at, absolute_expires_at)
            VALUES ('{organization.Id.Value}', gen_random_uuid(), '{bySession}', gen_random_uuid(), 'x', '\\x01', '{Stamp(s_now.AddDays(-1))}', '{Stamp(s_now.AddDays(1))}', '{Stamp(s_now.AddDays(1))}')
            """).ConfigureAwait(true);

        PeopleOutcome page = await this.Service()
            .ListPeopleAsync(Caller(organization, "owner"), Query() with { Page = 1, Sort = PeopleSort.LastSignIn, Descending = true })
            .ConfigureAwait(true);

        Assert.Equal([bySession, byRow, organization.Actor], page.Rows.Select(static r => r.AccountMemberId));
    }

    [Fact]
    public async Task PagesStopAtTheRowCap_AndAPagePastTheEndIsEmptyWithTheTrueTotal()
    {
        Organization organization = await this.SeedCrowdAsync().ConfigureAwait(true);
        StaffRecordService service = this.Service();
        RequestContext owner = Caller(organization, "owner");
        int everybody = (await this.PeopleAsync(organization).ConfigureAwait(true)).Count;

        foreach (PeopleQuery last in (PeopleQuery[])[Query() with { Page = 100, Limit = 100 }, Query() with { Page = 200, Limit = 50 }, Query() with { Page = 50 }])
        {
            PeopleOutcome page = await service.ListPeopleAsync(owner, last).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, page.Status);
            Assert.Empty(page.Rows);
            Assert.False(page.HasMore);
            Assert.Equal(new PageTotal(everybody, false), page.Total);
        }

        PeopleQuery[] refused =
        [
            Query() with { Page = 101, Limit = 100 }, Query() with { Page = 201, Limit = 50 }, Query() with { Page = -1 },
            Query() with { Page = 1, AfterName = "a" }, Query() with { Page = 1, AfterAccountId = Guid.CreateVersion7() },
            Query() with { Sort = PeopleSort.StartDate }, Query() with { Descending = true },
        ];
        foreach (PeopleQuery query in refused)
        {
            Assert.Equal(OpStatus.Invalid, (await service.ListPeopleAsync(owner, query).ConfigureAwait(true)).Status);
        }
    }

    [Fact]
    public async Task TheCount_StopsBehindItsCap_AndSaysThereIsMore()
    {
        Organization organization = await this.SeedCrowdAsync().ConfigureAwait(true);
        int everybody = (await this.PeopleAsync(organization).ConfigureAwait(true)).Count;
        PeopleFilter filter = new(
            string.Empty, StaffEmploymentFilter.All, false, 0, false, PeopleSignInFilter.All, Guid.Empty, Guid.Empty, null,
            true, false, true, false, DateOnly.FromDateTime(s_now.UtcDateTime), s_now, 5)
        {
            Numbered = true,
        };
        PostgresStaffRecordStore store = new(_runtime);

        PeoplePage capped = await store.ListPeopleAsync(organization.Id, filter with { CountCap = everybody - 1 }).ConfigureAwait(true);
        PeoplePage exact = await store.ListPeopleAsync(organization.Id, filter with { CountCap = everybody }).ConfigureAwait(true);

        Assert.Equal(new PageTotal(everybody - 1, true), capped.Total);
        Assert.Equal(new PageTotal(everybody, false), exact.Total);
    }

    [Fact]
    public async Task WhenRowsShift_TheTotalFollows_AndACursorShowsEverybodyWhoStaysOnce()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        List<Guid> records = [];
        foreach (string name in (string[])["bb", "cc", "dd", "ee", "ff"])
        {
            records.Add(await this.RecordAsync(organization, name).ConfigureAwait(true));
        }

        StaffRecordService service = this.Service();
        RequestContext owner = Caller(organization, "owner");
        PeopleQuery query = Query() with { Limit = 2 };
        int before = (await service.ListPeopleAsync(owner, query with { Page = 1 }).ConfigureAwait(true)).Total.Total;

        await this.DeleteRecordAsync(records[0]).ConfigureAwait(true);
        PeopleOutcome second = await service.ListPeopleAsync(owner, query with { Page = 2 }).ConfigureAwait(true);
        Assert.Equal(before - 1, second.Total.Total);

        // Six people were here, so page three held two; with two of them gone it is empty and tells the four that remain.
        await this.DeleteRecordAsync(records[1]).ConfigureAwait(true);
        PeopleOutcome third = await service.ListPeopleAsync(owner, query with { Page = 3 }).ConfigureAwait(true);
        Assert.Empty(third.Rows);
        Assert.Equal(before - 2, third.Total.Total);

        PeopleOutcome first = await service.ListPeopleAsync(owner, query).ConfigureAwait(true);
        _ = await this.RecordAsync(organization, "aa").ConfigureAwait(true);
        _ = await this.RecordAsync(organization, "gg").ConfigureAwait(true);
        await this.DeleteRecordAsync(records[2]).ConfigureAwait(true);
        PeopleRow last = first.Rows[^1];
        List<PeopleRow> rest = await this.ByCursorAsync(owner, query with { AfterName = last.SortName, AfterRecordId = last.RecordId }).ConfigureAwait(true);

        List<Guid> seen = [.. first.Rows.Concat(rest).Select(static r => r.RecordId).Where(static id => id != Guid.Empty)];
        Assert.Equal(seen.Count, seen.Distinct().Count());
        Assert.Contains(records[3], seen);
        Assert.Contains(records[4], seen);
    }

    private static PeopleQuery Query(string search = "")
        => new(search, StaffEmploymentFilter.All, false, 0, false, PeopleSignInFilter.All, Guid.Empty, Guid.Empty, string.Empty, Guid.Empty, Guid.Empty);

    private static string Stamp(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);

    // The order a page promises: the key of the sort with empty values last both ways, then the name, the id and the leg.
    private static List<Person> Ordered(List<Person> people, PeopleSort sort, bool descending)
    {
        IOrderedEnumerable<Person> ordered = sort == PeopleSort.Name
            ? descending
                ? people.OrderByDescending(static p => p.Name, StringComparer.Ordinal)
                : people.OrderBy(static p => p.Name, StringComparer.Ordinal)
            : people.OrderBy(p => Key(p, sort) is null);
        if (sort != PeopleSort.Name)
        {
            ordered = descending
                ? ordered.ThenByDescending(p => Key(p, sort), StringComparer.Ordinal)
                : ordered.ThenBy(p => Key(p, sort), StringComparer.Ordinal);
            ordered = ordered.ThenBy(static p => p.Name, StringComparer.Ordinal);
        }

        return [.. ordered.ThenBy(static p => p.SortId.ToString(), StringComparer.Ordinal).ThenBy(static p => p.Leg)];
    }

    private static string? Key(Person person, PeopleSort sort)
        => sort switch
        {
            PeopleSort.Department => person.Department,
            PeopleSort.StartDate => person.StartDate,
            PeopleSort.LastSignIn => person.LastSeen,
            PeopleSort.Name => person.Name,
            _ => throw new ArgumentOutOfRangeException(nameof(sort)),
        };

    // Everybody of the organization as the database holds them, read without the list's statements.
    private async Task<List<Person>> PeopleAsync(Organization organization)
    {
        using NpgsqlCommand command = _admin.CreateCommand(
            $"""
            SELECT 0, r.id, m.id, r.name_folded, NULLIF(lower(btrim(r.department)), ''), to_char(r.start_date, 'YYYY-MM-DD'),
                   to_char(m.last_seen_at AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS.MS')
            FROM staff_record r
            LEFT JOIN member m ON m.organization_id = r.organization_id AND m.id = r.member_id
            WHERE r.organization_id = '{organization.Id.Value}'
            UNION ALL
            SELECT 1, NULL, m.id, m.name_search, NULL, NULL, to_char(m.last_seen_at AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS.MS')
            FROM member m
            WHERE m.organization_id = '{organization.Id.Value}'
              AND NOT EXISTS (SELECT 1 FROM staff_record x WHERE x.organization_id = m.organization_id AND x.member_id = m.id)
            """);
        NpgsqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            List<Person> people = [];
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                people.Add(new Person(
                    reader.GetInt32(0),
                    await reader.IsDBNullAsync(1).ConfigureAwait(false) ? Guid.Empty : reader.GetGuid(1),
                    await reader.IsDBNullAsync(2).ConfigureAwait(false) ? Guid.Empty : reader.GetGuid(2),
                    reader.GetString(3),
                    await reader.IsDBNullAsync(4).ConfigureAwait(false) ? null : reader.GetString(4),
                    await reader.IsDBNullAsync(5).ConfigureAwait(false) ? null : reader.GetString(5),
                    await reader.IsDBNullAsync(6).ConfigureAwait(false) ? null : reader.GetString(6)));
            }

            return people;
        }
    }

    private async Task<(List<PeopleRow> Rows, List<PageTotal> Totals)> ByPagesAsync(RequestContext context, PeopleQuery query, int limit)
    {
        StaffRecordService service = this.Service();
        List<PeopleRow> rows = [];
        List<PageTotal> totals = [];
        for (int page = 1; ; page++)
        {
            PeopleOutcome outcome = await service.ListPeopleAsync(context, query with { Page = page, Limit = limit }).ConfigureAwait(false);
            Assert.Equal(OpStatus.Ok, outcome.Status);
            rows.AddRange(outcome.Rows);
            totals.Add(outcome.Total);
            if (!outcome.HasMore)
            {
                return (rows, totals);
            }
        }
    }

    private async Task<List<PeopleRow>> ByCursorAsync(RequestContext context, PeopleQuery query)
    {
        StaffRecordService service = this.Service();
        List<PeopleRow> rows = [];
        while (true)
        {
            PeopleOutcome page = await service.ListPeopleAsync(context, query with { Limit = 4 }).ConfigureAwait(false);
            Assert.Equal(OpStatus.Ok, page.Status);
            rows.AddRange(page.Rows);
            if (!page.HasMore)
            {
                return rows;
            }

            PeopleRow last = page.Rows[^1];
            query = query with
            {
                AfterName = last.SortName,
                AfterRecordId = last.RecordId,
                AfterAccountId = last.RecordId == Guid.Empty ? last.AccountMemberId : Guid.Empty,
            };
        }
    }

    private StaffRecordService Service()
        => new(
            new PostgresStaffRecordStore(_runtime),
            null,
            new MemberProvisioning(new PostgresMemberDirectory(_runtime), new PostgresOrganizationRoleStore(_runtime), new PostgresOrganizationStore(_runtime), _time),
            _time,
            NullLogger<StaffRecordService>.Instance);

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
            CancellationToken.None);
    }

    private async Task<Organization> SeedOrganizationAsync()
    {
        OrganizationId id = OrganizationId.NewVersion7();
        Organization organization = new(id, Guid.CreateVersion7());
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{id.Value}', 'o-{id.Value:N}', 'Organization', 1)").ConfigureAwait(false);
        await new PostgresOrganizationRoleStore(_runtime)
            .EnsureSystemRolesSeededAsync(id, SystemRoleCatalog.CreateSystemRoles(id, s_now))
            .ConfigureAwait(false);
        await this.ExecAsync(
            $"""
            INSERT INTO member (organization_id, id, display_name, organization_role, status)
            VALUES ('{id.Value}', '{organization.Actor}', 'zz', 1, 2)
            """).ConfigureAwait(false);
        return organization;
    }

    // Many people of few names, each key of each order sometimes empty: accounts alone, records alone and linked ones.
    private async Task<Organization> SeedCrowdAsync()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(false);
        await this.ExecAsync(
            $"""
            INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, last_seen_at, must_change_password)
            SELECT '{organization.Id.Value}', gen_random_uuid(), (ARRAY['aa', 'bb', 'cc'])[g % 3 + 1],
                   'p' || g || '@example.test', 1, CASE WHEN g % 7 = 0 THEN 3 ELSE 2 END,
                   CASE WHEN g % 5 = 0 THEN NULL ELSE timestamptz '{Stamp(s_now)}' - make_interval(days => g % 4) END, g % 13 = 0
            FROM generate_series(1, 45) g;
            INSERT INTO staff_record (organization_id, id, member_id, name, department, start_date, created_at, updated_at)
            SELECT '{organization.Id.Value}', gen_random_uuid(), m.id, m.display_name,
                   (ARRAY['Sales', 'kho', ''])[m.n % 3 + 1], CASE WHEN m.n % 4 = 0 THEN NULL ELSE date '2024-01-01' + (m.n % 3)::integer END, now(), now()
            FROM (SELECT id, display_name, row_number() OVER (ORDER BY id) AS n FROM member
                  WHERE organization_id = '{organization.Id.Value}' AND email_normalized IS NOT NULL) m
            WHERE m.n % 2 = 0;
            INSERT INTO staff_record (organization_id, id, name, department, start_date, created_at, updated_at)
            SELECT '{organization.Id.Value}', gen_random_uuid(), CASE WHEN g % 6 = 0 THEN 'hoso' ELSE (ARRAY['aa', 'bb', 'cc'])[g % 3 + 1] END,
                   (ARRAY['Sales', 'kho', ''])[g % 3 + 1], CASE WHEN g % 4 = 0 THEN NULL ELSE date '2024-01-01' + g % 3 END, now(), now()
            FROM generate_series(1, 20) g;
            INSERT INTO member_role (organization_id, member_id, role_id)
            SELECT m.organization_id, m.id, r.id
            FROM member m JOIN organization_role r ON r.organization_id = m.organization_id AND r.slug = '{SystemRoleCatalog.AuditorSlug}'
            WHERE m.organization_id = '{organization.Id.Value}' AND m.display_name = 'aa';
            """).ConfigureAwait(false);
        return organization;
    }

    private async Task<Guid> MemberAsync(Organization organization, string name, MemberStatus status = MemberStatus.Active)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO member (organization_id, id, display_name, organization_role, status)
            VALUES ('{organization.Id.Value}', '{id}', '{name}', 1, {(int)status})
            """).ConfigureAwait(false);
        return id;
    }

    private async Task<Guid> RecordAsync(Organization organization, string name, Guid? account = null, string department = "")
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO staff_record (organization_id, id, name, member_id, department, created_at, updated_at)
            VALUES ('{organization.Id.Value}', '{id}', '{name}', {(account is { } a ? "'" + a + "'" : "NULL")}, '{department}', now(), now())
            """).ConfigureAwait(false);
        return id;
    }

    private Task DeleteRecordAsync(Guid record) => this.ExecAsync($"DELETE FROM staff_record WHERE id = '{record}'");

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

    // SortId is the record's id for a record and the account's for an account alone; Leg puts the record first on a tie.
    private sealed record Person(int Leg, Guid RecordId, Guid AccountId, string Name, string? Department, string? StartDate, string? LastSeen)
    {
        public Guid SortId => this.Leg == 0 ? this.RecordId : this.AccountId;
    }
}
