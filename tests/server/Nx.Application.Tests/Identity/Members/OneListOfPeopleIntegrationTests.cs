// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Identity.People;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Abstractions.Persistence.Identity;
using Nx.Application.Identity;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.People;
using Nx.Application.Identity.StaffRecords;
using Nx.Application.Tests.Identity.Roles;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.People;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.StaffRecords;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Identity.Audit;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Infrastructure.Persistence.Identity.Roles;
using Nx.Infrastructure.Persistence.Identity.StaffRecords;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Storage;
using Xunit;
using Xunit.Abstractions;

namespace Nx.Application.Tests.Identity.Members;

/// <summary>The one list of people and what is done from it, on PostgreSQL through the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class OneListOfPeopleIntegrationTests : IAsyncLifetime
{
    private const string Password = "Mat-khau-thu-1";
    private const string HrRead = "staff.record.read";
    private const string HrManage = "staff.record.manage";
    private const string MemberRead = "organization.member.read";
    private const string MemberUpdate = "organization.member.update";
    private const string MemberCreate = "organization.member.create";
    private const string RoleRead = "organization.role.read";

    private static readonly DateTimeOffset s_now = new(2026, 6, 15, 8, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private readonly FakeTimeProvider _time = new(s_now);
    private readonly ITestOutputHelper _output;

    private NpgsqlDataSource _admin = null!;
    private NpgsqlDataSource _runtime = null!;

    public OneListOfPeopleIntegrationTests(ITestOutputHelper output) => _output = output;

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

    [Fact]
    public async Task ListPeople_ShowsEveryKindOfPersonOnce_AndNothingOfAnotherOrganization()
    {
        Organization a = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Organization b = await this.SeedOrganizationAsync().ConfigureAwait(true);

        Guid linked = await this.MemberAsync(a, "Bình", "binh@example.test").ConfigureAwait(true);
        Guid linkedRecord = await this.RecordAsync(a, "Bình Hồ Sơ", linked, "Lien.He@example.test").ConfigureAwait(true);
        Guid recordAlone = await this.RecordAsync(a, "Cường").ConfigureAwait(true);
        Guid accountAlone = await this.MemberAsync(a, "Dung", "dung@example.test", lastSeen: s_now).ConfigureAwait(true);
        Guid lockedAlone = await this.MemberAsync(a, "Khoá Một", "khoa1@example.test", MemberStatus.Disabled).ConfigureAwait(true);
        Guid locked = await this.MemberAsync(a, "Khoá Hai", "khoa2@example.test", MemberStatus.Disabled).ConfigureAwait(true);
        Guid lockedRecord = await this.RecordAsync(a, "Khoá Hai", locked).ConfigureAwait(true);
        Guid neverIn = await this.MemberAsync(a, "Mới", "moi@example.test", lastSeen: null).ConfigureAwait(true);
        // An erased account: with a record that was kept and lost its link, and without one.
        Guid erased = await this.MemberAsync(a, "Đã Xoá", "xoa@example.test").ConfigureAwait(true);
        Guid keptRecord = await this.RecordAsync(a, "Giữ Lại", erased).ConfigureAwait(true);
        Guid erasedAlone = await this.MemberAsync(a, "Đã Xoá Nữa", "xoa2@example.test").ConfigureAwait(true);
        await this.EraseAsync(a, erased).ConfigureAwait(true);
        await this.EraseAsync(a, erasedAlone).ConfigureAwait(true);
        Guid left = await this.RecordAsync(a, "Nghỉ Rồi").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE staff_record SET leaving_date = date '2026-01-31' WHERE id = '{left}'").ConfigureAwait(true);

        Guid foreignMember = await this.MemberAsync(b, "Dung", "dung@example.test").ConfigureAwait(true);
        _ = await this.RecordAsync(b, "Cường").ConfigureAwait(true);

        PeopleOutcome all = await this.People().ListPeopleAsync(Caller(a, "owner"), Query()).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, all.Status);
        Assert.False(all.HasMore);
        Assert.Equal(
            Sorted(
            [
                (linkedRecord, linked), (recordAlone, Guid.Empty), (Guid.Empty, accountAlone), (Guid.Empty, lockedAlone),
                (lockedRecord, locked), (Guid.Empty, neverIn), (keptRecord, Guid.Empty), (left, Guid.Empty),
                (Guid.Empty, a.Actor),
            ]),
            Sorted(all.Rows.Select(static r => (r.RecordId, r.AccountMemberId))));
        Assert.DoesNotContain(all.Rows, r => r.AccountMemberId == foreignMember);
        Assert.Equal(Sorted(all.Rows.Where(static r => r.AccountMemberId != Guid.Empty).Select(static r => (r.AccountMemberId, Guid.Empty))),
            Sorted(all.Accounts.Select(static x => (x.Id.Value, Guid.Empty))));

        // With the member search alone a locked account is in no answer of its own, and one with a record reads like any other.
        RequestContext reader = Caller(a, HrRead, MemberRead);
        PeopleOutcome seen = await this.People().ListPeopleAsync(reader, Query()).ConfigureAwait(true);
        Assert.DoesNotContain(seen.Rows, r => r.AccountMemberId == lockedAlone);
        Assert.Empty(seen.Accounts);
        PeopleRow lockedRow = Assert.Single(seen.Rows, r => r.RecordId == lockedRecord);
        Assert.Equal((locked, "Khoá Hai", "Khoá Hai", "khoa2@example.test"), (lockedRow.AccountMemberId, lockedRow.Name, lockedRow.AccountName, lockedRow.AccountEmail));
        foreach (string search in new[] { "khoa mot", "khoa1@example" })
        {
            Assert.Empty((await this.People().ListPeopleAsync(reader, Query(search)).ConfigureAwait(true)).Rows);
        }

        Assert.Empty((await this.People().ListPeopleAsync(reader, Query() with { AccountMemberId = lockedAlone }).ConfigureAwait(true)).Rows);
    }

    [Fact]
    public async Task Paging_ThroughEveryFilter_FindsWhatOneFullReadFinds_EachOnce()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        await this.BulkAsync(organization, 180).ConfigureAwait(true);

        // Two people of one name: two records, two accounts, and a record beside an account.
        _ = await this.RecordAsync(organization, "Trùng Tên").ConfigureAwait(true);
        _ = await this.RecordAsync(organization, "Trùng Tên").ConfigureAwait(true);
        _ = await this.MemberAsync(organization, "Trùng Tên", "t1@example.test").ConfigureAwait(true);
        _ = await this.MemberAsync(organization, "Trùng Tên", "t2@example.test").ConfigureAwait(true);

        RequestContext owner = Caller(organization, "owner");
        PeopleQuery[] queries =
        [
            Query(),
            Query("person"),
            Query("nguyen thi dang"),
            Query() with { Employment = StaffEmploymentFilter.Working },
            Query() with { Employment = StaffEmploymentFilter.Left },
            Query() with { MissingOnly = true },
            Query() with { ContractExpiringDays = 30 },
            Query() with { RetentionOverOnly = true },
            .. Enum.GetValues<PeopleSignInFilter>().Where(static f => f != PeopleSignInFilter.All).Select(static f => Query() with { SignIn = f }),
        ];
        await this.ExecAsync($"INSERT INTO staff_retention (organization_id, months) VALUES ('{organization.Id.Value}', 12)").ConfigureAwait(true);

        foreach (PeopleQuery query in queries)
        {
            List<(Guid, Guid)> paged = [];
            PeopleQuery next = query;
            while (true)
            {
                PeopleOutcome page = await this.People().ListPeopleAsync(owner, next).ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, page.Status);
                Assert.True(page.Rows.Count <= StaffRecordPolicy.PageSize);
                paged.AddRange(page.Rows.Select(static r => (r.RecordId, r.AccountMemberId)));
                if (!page.HasMore)
                {
                    break;
                }

                PeopleRow last = page.Rows[^1];
                next = query with
                {
                    AfterName = last.SortName,
                    AfterRecordId = last.RecordId,
                    AfterAccountId = last.RecordId == Guid.Empty ? last.AccountMemberId : Guid.Empty,
                };
            }

            PeoplePage full = await new PostgresPeopleStore(_runtime).ListPeopleAsync(organization.Id, this.Full(query)).ConfigureAwait(true);
            Assert.NotEmpty(full.Rows);
            Assert.Equal(full.Rows.Select(static r => (r.RecordId, r.AccountMemberId)), paged);
            Assert.Equal(paged.Count, paged.Distinct().Count());
        }
    }

    [Theory]
    [InlineData("", false, false, false, false)]
    [InlineData(HrRead, true, false, false, false)]
    [InlineData(HrRead + "," + MemberRead, true, true, false, false)]
    [InlineData(HrRead + "," + MemberUpdate, true, false, false, false)]
    [InlineData(HrRead + "," + MemberRead + "," + MemberUpdate, true, true, true, false)]
    [InlineData(HrRead + "," + MemberRead + "," + MemberUpdate + "," + RoleRead, true, true, true, true)]
    [InlineData("owner", true, true, true, true)]
    public async Task WhatACallerSeesOfAccounts_FollowsTheMemberPermissions(string who, bool records, bool accounts, bool administers, bool roles)
    {
        ArgumentNullException.ThrowIfNull(who);
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Guid linked = await this.MemberAsync(organization, "An", "tai.khoan.an@example.test").ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization, "An Hồ Sơ", linked, "rieng@example.test").ConfigureAwait(true);
        await this.ExecAsync(
            $"""
            UPDATE staff_record SET employee_code = 'NV7', position = 'Kế toán', department = 'Phòng B', leaving_date = date '2030-01-02'
            WHERE id = '{record}';
            INSERT INTO staff_contract (organization_id, record_id, id, contract_type, number, signing_date, expiry)
            VALUES ('{organization.Id.Value}', '{record}', gen_random_uuid(), 2, 'HD', date '2026-01-01', date '2026-07-01');
            """).ConfigureAwait(true);
        Guid alone = await this.MemberAsync(organization, "Bảo", "bao@example.test").ConfigureAwait(true);
        RequestContext caller = Caller(organization, who.Split(',', StringSplitOptions.RemoveEmptyEntries));

        PeopleOutcome all = await this.People().ListPeopleAsync(caller, Query()).ConfigureAwait(true);
        Assert.Equal(records ? OpStatus.Ok : OpStatus.Forbidden, all.Status);
        foreach (PeopleSignInFilter filter in Enum.GetValues<PeopleSignInFilter>())
        {
            bool allowed = records && (filter switch
            {
                PeopleSignInFilter.All or PeopleSignInFilter.NoSignIn => true,
                PeopleSignInFilter.Elevated => administers && roles,
                PeopleSignInFilter.Locked or PeopleSignInFilter.NotYetIn or PeopleSignInFilter.Unseen30Days
                    or PeopleSignInFilter.Unseen90Days or PeopleSignInFilter.RoleEnding or _ => administers,
            });
            PeopleOutcome filtered = await this.People().ListPeopleAsync(caller, Query() with { SignIn = filter }).ConfigureAwait(true);
            Assert.Equal(allowed ? OpStatus.Ok : OpStatus.Forbidden, filtered.Status);
        }

        if (!records)
        {
            return;
        }

        PeopleRow row = Assert.Single(all.Rows, r => r.RecordId == record);
        Assert.Equal(
            new PeopleRow(
                record, linked, "An Hồ Sơ", "an ho so", "An", accounts ? "tai.khoan.an@example.test" : string.Empty,
                "rieng@example.test", "NV7", "Kế toán", "Phòng B", new DateOnly(2030, 1, 2), new DateOnly(2026, 7, 1), row.Missing),
            row);
        Assert.NotEqual(StaffMissingFields.None, row.Missing);
        Assert.Equal(accounts, all.Rows.Any(r => r.AccountMemberId == alone));
        Assert.Equal(administers, all.Accounts.Count > 0);

        // By account e-mail only with the member search; by the record's own e-mail with the record right.
        Assert.Equal(accounts, (await this.People().ListPeopleAsync(caller, Query("tai.khoan.an@")).ConfigureAwait(true)).Rows.Count == 1);
        _ = Assert.Single((await this.People().ListPeopleAsync(caller, Query("rieng@")).ConfigureAwait(true)).Rows);

        // One person, by either id.
        Assert.Equal(row, Assert.Single((await this.People().ListPeopleAsync(caller, Query("nobody") with { RecordId = record }).ConfigureAwait(true)).Rows));
        Assert.Equal(row, Assert.Single((await this.People().ListPeopleAsync(caller, Query() with { AccountMemberId = linked }).ConfigureAwait(true)).Rows));
        Assert.Equal(accounts ? 1 : 0, (await this.People().ListPeopleAsync(caller, Query() with { AccountMemberId = alone }).ConfigureAwait(true)).Rows.Count);
        Assert.Equal(OpStatus.Invalid, (await this.People().ListPeopleAsync(caller, Query() with { RecordId = record, AccountMemberId = linked }).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Pictures_GoWithTheirAccounts_WithinOneOrganization_ThroughTheRuntimeRole()
    {
        Organization a = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Organization b = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Guid pictured = await this.MemberAsync(a, "Bình", "binh@example.test").ConfigureAwait(true);
        Guid locked = await this.MemberAsync(a, "Khoá", "khoa@example.test", MemberStatus.Disabled).ConfigureAwait(true);
        Guid without = await this.MemberAsync(a, "Dung", "dung@example.test").ConfigureAwait(true);
        Guid erased = await this.MemberAsync(a, "Đã Xoá", "xoa@example.test").ConfigureAwait(true);
        Guid foreign = await this.MemberAsync(b, "Lạ", "la@example.test").ConfigureAwait(true);
        Guid record = await this.RecordAsync(a, "Bình Hồ Sơ", pictured).ConfigureAwait(true);
        Guid alone = await this.RecordAsync(a, "Không Đăng Nhập").ConfigureAwait(true);
        Guid keptRecord = await this.RecordAsync(a, "Giữ Lại", erased).ConfigureAwait(true);
        Dictionary<Guid, Guid> pictures = new()
        {
            [pictured] = Guid.CreateVersion7(),
            [locked] = Guid.CreateVersion7(),
            [erased] = Guid.CreateVersion7(),
            [foreign] = Guid.CreateVersion7(),
        };
        foreach ((Guid member, Guid picture) in pictures)
        {
            await this.ExecAsync($"UPDATE member SET avatar_object_id = '{picture}' WHERE id = '{member}'").ConfigureAwait(true);
        }

        // Erasure empties the picture; marked alone too, so that the read does not depend on that.
        await this.ExecAsync($"UPDATE member SET erased_at = now() WHERE id = '{erased}'").ConfigureAwait(true);

        MemberPicturesOutcome read = await this.Accounts()
            .GetMemberPicturesAsync(Caller(a, "member"), [new(pictured), new(locked), new(without), new(erased), new(foreign), MemberId.NewVersion7()])
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, read.Status);
        Assert.Equal(
            Sorted([(pictured, pictures[pictured]), (locked, pictures[locked])]),
            Sorted(read.Pictures.Select(static p => (p.Key.Value, p.Value.Value))));

        PeopleOutcome all = await this.People().ListPeopleAsync(Caller(a, "owner"), Query()).ConfigureAwait(true);
        Assert.Equal(pictures[pictured], Assert.Single(all.Rows, r => r.RecordId == record).AccountAvatarObjectId);
        Assert.Equal(pictures[locked], Assert.Single(all.Rows, r => r.AccountMemberId == locked).AccountAvatarObjectId);
        Assert.Equal(Guid.Empty, Assert.Single(all.Rows, r => r.AccountMemberId == without).AccountAvatarObjectId);
        Assert.Equal(Guid.Empty, Assert.Single(all.Rows, r => r.RecordId == alone).AccountAvatarObjectId);
        Assert.Equal(Guid.Empty, Assert.Single(all.Rows, r => r.RecordId == keptRecord).AccountAvatarObjectId);
    }

    [Fact]
    public async Task SignInChoices_FollowThePortalsRulesAtTheirLimits()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        TimeSpan month = TimeSpan.FromDays(30);
        TimeSpan quarter = TimeSpan.FromDays(90);
        TimeSpan tick = TimeSpan.FromMilliseconds(1);

        Guid exactlyMonth = await this.MemberAsync(organization, "M1", "m1@example.test", lastSeen: s_now - month).ConfigureAwait(true);
        Guid pastMonth = await this.MemberAsync(organization, "M2", "m2@example.test", lastSeen: s_now - month - tick).ConfigureAwait(true);
        Guid pastQuarter = await this.MemberAsync(organization, "M3", "m3@example.test", lastSeen: s_now - quarter - tick).ConfigureAwait(true);
        Guid live = await this.MemberAsync(organization, "M4", "m4@example.test", lastSeen: s_now - quarter - tick).ConfigureAwait(true);
        await this.ExecAsync(
            $"""
            INSERT INTO device_session (organization_id, id, member_id, device_id, device_name, token_hash, last_seen_at, idle_expires_at, absolute_expires_at)
            VALUES ('{organization.Id.Value}', gen_random_uuid(), '{live}', gen_random_uuid(), 'Test', decode('00', 'hex'),
                    '{Stamp(s_now - quarter - tick)}', '{Stamp(s_now.AddDays(1))}', '{Stamp(s_now.AddDays(1))}')
            """).ConfigureAwait(true);
        Guid never = await this.MemberAsync(organization, "M5", "m5@example.test", lastSeen: null).ConfigureAwait(true);
        Guid disabled = await this.MemberAsync(organization, "M6", "m6@example.test", MemberStatus.Disabled, lastSeen: null).ConfigureAwait(true);
        Guid temporary = await this.MemberAsync(organization, "M7", "m7@example.test").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE member SET must_change_password = true WHERE id = '{temporary}'").ConfigureAwait(true);

        Guid role = await this.RoleAsync(organization, "temp", 100).ConfigureAwait(true);
        Guid high = await this.RoleAsync(organization, "high", SystemRoleCatalog.AdminPriority).ConfigureAwait(true);
        Guid below = await this.RoleAsync(organization, "below", SystemRoleCatalog.AdminPriority - 1).ConfigureAwait(true);
        Guid endsInSeven = await this.MemberAsync(organization, "R1", "r1@example.test").ConfigureAwait(true);
        Guid endsLater = await this.MemberAsync(organization, "R2", "r2@example.test").ConfigureAwait(true);
        Guid ended = await this.MemberAsync(organization, "R3", "r3@example.test").ConfigureAwait(true);
        Guid elevated = await this.MemberAsync(organization, "E1", "e1@example.test").ConfigureAwait(true);
        Guid almost = await this.MemberAsync(organization, "E2", "e2@example.test").ConfigureAwait(true);
        Guid was = await this.MemberAsync(organization, "E3", "e3@example.test").ConfigureAwait(true);
        await this.GrantAsync(organization, endsInSeven, role, s_now.AddDays(7)).ConfigureAwait(true);
        await this.GrantAsync(organization, endsLater, role, s_now.AddDays(7) + tick).ConfigureAwait(true);
        await this.GrantAsync(organization, ended, role, s_now).ConfigureAwait(true);
        await this.GrantAsync(organization, elevated, high, null).ConfigureAwait(true);
        await this.GrantAsync(organization, almost, below, null).ConfigureAwait(true);
        await this.GrantAsync(organization, was, high, s_now).ConfigureAwait(true);

        RequestContext owner = Caller(organization, "owner");
        async Task<HashSet<Guid>> InAsync(PeopleSignInFilter filter)
            => [.. (await this.People().ListPeopleAsync(owner, Query() with { SignIn = filter }).ConfigureAwait(false)).Rows.Select(static r => r.AccountMemberId)];

        Assert.Equal<IEnumerable<Guid>>(new HashSet<Guid> { pastMonth, pastQuarter }.Order(), (await InAsync(PeopleSignInFilter.Unseen30Days).ConfigureAwait(true)).Order());
        Assert.Equal([pastQuarter], await InAsync(PeopleSignInFilter.Unseen90Days).ConfigureAwait(true));
        HashSet<Guid> notYet = await InAsync(PeopleSignInFilter.NotYetIn).ConfigureAwait(true);
        Assert.Contains(never, notYet);
        Assert.Contains(temporary, notYet);
        Assert.DoesNotContain(disabled, notYet);
        Assert.DoesNotContain(exactlyMonth, notYet);
        Assert.Equal([disabled], await InAsync(PeopleSignInFilter.Locked).ConfigureAwait(true));
        Assert.Equal([endsInSeven], await InAsync(PeopleSignInFilter.RoleEnding).ConfigureAwait(true));
        Assert.Equal([elevated], await InAsync(PeopleSignInFilter.Elevated).ConfigureAwait(true));
    }

    [Fact]
    public async Task EnsureStaffRecord_MakesOneRecordAndOneAuditRow()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Organization other = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Guid account = await this.MemberAsync(organization, "Hạnh", "hanh@example.test").ConfigureAwait(true);
        Guid taken = await this.RecordAsync(organization, "Người Khác").ConfigureAwait(true);
        StaffRecordService service = this.Service();
        RequestContext owner = Caller(organization, "owner");
        Guid record = Guid.CreateVersion7();

        foreach (string[] missing in new[] { new[] { HrManage, MemberRead }, [HrRead, MemberRead], [HrRead, HrManage] })
        {
            Assert.Equal(OpStatus.Forbidden, (await service.EnsureAsync(Caller(organization, missing), account, record).ConfigureAwait(true)).Status);
        }

        Assert.Equal((OpStatus.Invalid, Guid.Empty), await service.EnsureAsync(owner, Guid.Empty, record).ConfigureAwait(true));
        Assert.Equal((OpStatus.Invalid, Guid.Empty), await service.EnsureAsync(owner, account, Guid.Empty).ConfigureAwait(true));
        Assert.Equal((OpStatus.Conflict, Guid.Empty), await service.EnsureAsync(owner, account, taken).ConfigureAwait(true));
        Assert.Equal((OpStatus.NotFound, Guid.Empty), await service.EnsureAsync(Caller(other, "owner"), account, record).ConfigureAwait(true));
        Assert.Equal(0L, await this.AuditsAsync(AuditAction.StaffRecordCreated).ConfigureAwait(true));

        RequestContext enough = Caller(organization, HrRead, HrManage, MemberRead);
        (OpStatus Status, Guid RecordId)[] both = await Task.WhenAll(
            service.EnsureAsync(enough, account, record),
            service.EnsureAsync(enough, account, Guid.CreateVersion7())).ConfigureAwait(true);
        Assert.Equal(both[0], both[1]);
        Assert.Equal(OpStatus.Ok, both[0].Status);
        Assert.Equal(both[0], await service.EnsureAsync(owner, account, record).ConfigureAwait(true));
        Assert.Equal(both[0], await service.EnsureAsync(owner, account, Guid.CreateVersion7()).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM staff_record WHERE member_id = '{account}'").ConfigureAwait(true));
        Assert.Equal("Hạnh", await this.ScalarAsync<string>($"SELECT name FROM staff_record WHERE member_id = '{account}'").ConfigureAwait(true));
        Assert.Equal(1L, await this.AuditsAsync(AuditAction.StaffRecordCreated).ConfigureAwait(true));

        Guid gone = await this.MemberAsync(organization, "Đi", "di@example.test").ConfigureAwait(true);
        await this.EraseAsync(organization, gone).ConfigureAwait(true);
        Assert.Equal((OpStatus.NotFound, Guid.Empty), await service.EnsureAsync(owner, gone, Guid.CreateVersion7()).ConfigureAwait(true));
    }

    [Fact]
    public async Task GiveSignIn_RefusedForAnyReason_LeavesNeitherAccountNorLink()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        StaffRecordService service = this.Service();
        RequestContext owner = Caller(organization, "owner");
        Guid record = await this.RecordAsync(organization, "Khang").ConfigureAwait(true);
        Guid taken = await this.MemberAsync(organization, "Có Rồi", "co.roi@example.test").ConfigureAwait(true);
        Guid holds = await this.RecordAsync(organization, "Đã Có", taken).ConfigureAwait(true);
        Guid staffRole = await this.RoleAsync(organization, "hr-role", 100, HrRead).ConfigureAwait(true);
        Guid plain = await this.RoleAsync(organization, "plain", 100).ConfigureAwait(true);
        Assert.NotEqual(staffRole, plain);
        long members = await this.MembersAsync(organization).ConfigureAwait(true);

        RequestContext creator = Caller(organization, HrRead, HrManage, MemberCreate);
        ProvisionMemberCommand account = Account("khang@example.test");
        (RequestContext Context, Guid Record, long Version, ProvisionMemberCommand Command, OpStatus Expected)[] refused =
        [
            (owner, record, 1, account with { InitialPassword = string.Empty }, OpStatus.Invalid),
            (owner, record, 1, account with { InitialPassword = "        " }, OpStatus.Invalid),
            (owner, record, 1, account with { InitialPassword = "a1" }, OpStatus.Invalid),
            (owner, record, 1, Account("co.roi@example.test"), OpStatus.Conflict),
            (owner, record, 9, account, OpStatus.Stale),
            (owner, holds, 1, account, OpStatus.Conflict),
            // A record with an account is Conflict before the version is looked at.
            (owner, holds, 9, account, OpStatus.Conflict),
            (owner, Guid.CreateVersion7(), 1, account, OpStatus.NotFound),
            (creator, record, 1, account with { RoleSlugs = [SystemRoleCatalog.AdminSlug] }, OpStatus.Forbidden),
            (Caller(organization, "admin", HrRead, HrManage, MemberCreate), record, 1, account with { RoleSlugs = ["hr-role"] }, OpStatus.Forbidden),
            (Caller(organization, HrRead, HrManage), record, 1, account, OpStatus.Forbidden),
            (Caller(organization, HrRead, MemberCreate), record, 1, account, OpStatus.Forbidden),
        ];
        foreach ((RequestContext context, Guid target, long version, ProvisionMemberCommand command, OpStatus expected) in refused)
        {
            ProvisionMemberOutcome outcome = await service.GiveSignInAsync(context, target, version, command).ConfigureAwait(true);
            Assert.Equal(expected, outcome.Status);
            Assert.Equal(default, outcome.MemberId);
            Assert.Equal(members, await this.MembersAsync(organization).ConfigureAwait(true));
            Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM staff_record WHERE id = '{record}' AND member_id IS NOT NULL").ConfigureAwait(true));
        }

        // The other way round: the account made here takes the address from a later plain creation.
        ProvisionMemberOutcome made = await service.GiveSignInAsync(owner, record, 1, account).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, made.Status);
        Assert.Equal(made.MemberId.Value, await this.ScalarAsync<Guid>($"SELECT member_id FROM staff_record WHERE id = '{record}'").ConfigureAwait(true));
        MemberAccountService accounts = this.Accounts();
        Assert.Equal(OpStatus.Conflict, (await accounts.ProvisionMemberAsync(owner, account).ConfigureAwait(true)).Status);
        Assert.Equal(members + 1, await this.MembersAsync(organization).ConfigureAwait(true));

        // The lost first try asked again: a record with an account, whatever the password.
        Assert.Equal(OpStatus.Conflict, (await service.GiveSignInAsync(owner, record, 1, account with { InitialPassword = "Khac-han-2" }).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task GiveSignIn_AndProvisionMember_TwiceAtOnce_MakeOneAccount()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        StaffRecordService service = this.Service();
        MemberAccountService accounts = this.Accounts();
        RequestContext owner = Caller(organization, "owner");
        Guid first = await this.RecordAsync(organization, "Một").ConfigureAwait(true);
        Guid second = await this.RecordAsync(organization, "Hai").ConfigureAwait(true);
        long members = await this.MembersAsync(organization).ConfigureAwait(true);

        ProvisionMemberOutcome[] both = await Task.WhenAll(
            service.GiveSignInAsync(owner, first, 1, Account("mot@example.test")),
            service.GiveSignInAsync(owner, second, 1, Account("mot@example.test"))).ConfigureAwait(true);
        Assert.Equal([OpStatus.Ok, OpStatus.Conflict], both.Select(static o => o.Status).Order());
        ProvisionMemberOutcome[] plain = await Task.WhenAll(
            accounts.ProvisionMemberAsync(owner, Account("hai@example.test")),
            accounts.ProvisionMemberAsync(owner, Account("hai@example.test"))).ConfigureAwait(true);
        Assert.Equal([OpStatus.Ok, OpStatus.Conflict], plain.Select(static o => o.Status).Order());
        Assert.Equal(members + 2, await this.MembersAsync(organization).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM staff_record WHERE member_id IS NOT NULL").ConfigureAwait(true));
    }

    [Fact]
    public async Task GiveSignIn_WhenTheRoleCatalogChangedMeanwhile_DecidesAgain()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Guid role = await this.RoleAsync(organization, "plain", 100).ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization, "Lan").ConfigureAwait(true);
        long members = await this.MembersAsync(organization).ConfigureAwait(true);

        // The role rises above the caller between the decision and the write.
        (IStaffRecordStore store, ChangingStaffRecordStore proxy) = ChangingStaffRecordStore.Around(new PostgresStaffRecordStore(_runtime), () => this.ExecAsync(
            $"UPDATE organization_role SET priority = 250, revision = nextval('organization_role_revision_seq') WHERE id = '{role}'"));
        ProvisionMemberOutcome outcome = await this.Service(store).GiveSignInAsync(
            Caller(organization, "admin", HrRead, HrManage),
            record,
            1,
            Account("lan@example.test") with { RoleSlugs = ["plain"] }).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, outcome.Status);
        Assert.Equal(1, proxy.Writes);
        Assert.Equal(members, await this.MembersAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task GiveSignIn_TakesThePermissionLockBeforeAnyRow()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization, "Minh").ConfigureAwait(true);
        NpgsqlConnection holder = await _admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (transaction.ConfigureAwait(true))
            {
                Type sql = typeof(PostgresStaffRecordStore).Assembly.GetType("Nx.Infrastructure.Persistence.Identity.Roles.OrganizationRoleSql", throwOnError: true)!;
                string lockSql = (string)sql.GetField("LockPermissionWrites", BindingFlags.Static | BindingFlags.Public)!.GetRawConstantValue()!;
                using (NpgsqlCommand take = new(lockSql, holder, transaction))
                {
                    _ = take.Parameters.AddWithValue(organization.Id.Value);
                    _ = await take.ExecuteNonQueryAsync().ConfigureAwait(true);
                }

                Task<ProvisionMemberOutcome> writing = this.Service().GiveSignInAsync(Caller(organization, "owner"), record, 1, Account("minh@example.test"));
                await this.WaitForAdvisoryWaiterAsync().ConfigureAwait(true);
                Assert.False(writing.IsCompleted);

                // While it waits, the record is still free.
                await this.ExecAsync($"SELECT 1 FROM staff_record WHERE id = '{record}' FOR UPDATE NOWAIT").ConfigureAwait(true);
                await transaction.RollbackAsync().ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, (await writing.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true)).Status);
            }
        }
    }

    [Theory]
    [InlineData("leaving_date = date '2020-01-01'")]
    [InlineData("phone = '000'")]
    [InlineData("gender = 1")]
    [InlineData("position = 'Kế toán'")]
    [InlineData("removable_as_mistake = false")]
    [InlineData("contract")]
    [InlineData("pay")]
    [InlineData("event")]
    [InlineData("year")]
    [InlineData("file")]
    [InlineData("manager")]
    public async Task Merge_TheRecordThatIsNotEmptyStays_InEitherOrder(string filled)
    {
        ArgumentNullException.ThrowIfNull(filled);
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        StaffRecordService service = this.Service();
        RequestContext owner = Caller(organization, "owner");

        foreach (bool filledFirst in new[] { true, false })
        {
            Guid full = await this.RecordAsync(organization, "Đủ").ConfigureAwait(true);
            Guid empty = await this.RecordAsync(organization, "Trống", email: "trong@example.test").ConfigureAwait(true);
            await this.FillAsync(organization, full, filled).ConfigureAwait(true);
            (Guid first, Guid second) = filledFirst ? (full, empty) : (empty, full);

            (OpStatus status, Guid kept) = await service.MergeAsync(owner, first, await this.VersionAsync(first).ConfigureAwait(true), second, await this.VersionAsync(second).ConfigureAwait(true)).ConfigureAwait(true);

            Assert.Equal((OpStatus.Ok, full), (status, kept));
            Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM staff_record WHERE id = '{empty}'").ConfigureAwait(true));
            Assert.Equal("trong@example.test", await this.ScalarAsync<string>($"SELECT email FROM staff_record WHERE id = '{full}'").ConfigureAwait(true));
        }

        // Neither empty: nothing is written.
        Guid one = await this.RecordAsync(organization, "Một").ConfigureAwait(true);
        Guid two = await this.RecordAsync(organization, "Hai").ConfigureAwait(true);
        await this.FillAsync(organization, one, filled).ConfigureAwait(true);
        await this.FillAsync(organization, two, "nationality = 'X'").ConfigureAwait(true);
        Assert.Equal(
            (OpStatus.Conflict, Guid.Empty),
            await service.MergeAsync(owner, one, await this.VersionAsync(one).ConfigureAwait(true), two, await this.VersionAsync(two).ConfigureAwait(true)).ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM staff_record WHERE id IN ('{one}', '{two}')").ConfigureAwait(true));
    }

    [Fact]
    public async Task Merge_MovesTheAccount_AndRefusesTwoAccountsAHoldAStaleVersionAndALowerRank()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        StaffRecordService service = this.Service();
        RequestContext owner = Caller(organization, "owner");

        // The account on either side ends on the record that stays; two empty records keep the first.
        foreach (bool onFirst in new[] { true, false })
        {
            Guid account = await this.MemberAsync(organization, "Có", $"co{onFirst}@example.test").ConfigureAwait(true);
            Guid first = await this.RecordAsync(organization, "Một", onFirst ? account : null).ConfigureAwait(true);
            Guid second = await this.RecordAsync(organization, "Hai", onFirst ? null : account).ConfigureAwait(true);
            Assert.Equal((OpStatus.Ok, first), await service.MergeAsync(owner, first, 1, second, 1).ConfigureAwait(true));
            Assert.Equal(account, await this.ScalarAsync<Guid>($"SELECT member_id FROM staff_record WHERE id = '{first}'").ConfigureAwait(true));
        }

        Guid x = await this.MemberAsync(organization, "X", "x@example.test").ConfigureAwait(true);
        Guid y = await this.MemberAsync(organization, "Y", "y@example.test").ConfigureAwait(true);
        Guid withX = await this.RecordAsync(organization, "X", x).ConfigureAwait(true);
        Guid withY = await this.RecordAsync(organization, "Y", y).ConfigureAwait(true);
        Assert.Equal(OpStatus.Conflict, (await service.MergeAsync(owner, withX, 1, withY, 1).ConfigureAwait(true)).Status);

        Guid a = await this.RecordAsync(organization, "A").ConfigureAwait(true);
        Guid b = await this.RecordAsync(organization, "B").ConfigureAwait(true);
        Assert.Equal(OpStatus.Stale, (await service.MergeAsync(owner, a, 2, b, 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Stale, (await service.MergeAsync(owner, a, 1, b, 2).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.MergeAsync(owner, a, 1, a, 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.MergeAsync(owner, a, 1, Guid.CreateVersion7(), 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await service.MergeAsync(Caller(organization, HrRead, HrManage), a, 1, b, 1).ConfigureAwait(true)).Status);
        await this.ExecAsync($"UPDATE organization SET legal_hold = true WHERE id = '{organization.Id.Value}'").ConfigureAwait(true);
        Assert.Equal(OpStatus.Conflict, (await service.MergeAsync(owner, a, 1, b, 1).ConfigureAwait(true)).Status);
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM staff_record WHERE id IN ('{a}', '{b}')").ConfigureAwait(true));
    }

    [Fact]
    public async Task AFaultBetweenTwoWrites_LeavesNothingBehind()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        StaffRecordService service = this.Service();
        RequestContext owner = Caller(organization, "owner");
        Guid account = await this.MemberAsync(organization, "Nga", "nga@example.test").ConfigureAwait(true);
        Guid holder = await this.MemberAsync(organization, "Oanh", "oanh@example.test").ConfigureAwait(true);
        Guid bare = await this.RecordAsync(organization, "Phúc").ConfigureAwait(true);
        Guid kept = await this.RecordAsync(organization, "Quân").ConfigureAwait(true);
        Guid going = await this.RecordAsync(organization, "Quân", holder).ConfigureAwait(true);
        string before = await this.SnapshotAsync(organization).ConfigureAwait(true);
        await this.ExecAsync(
            """
            CREATE FUNCTION nx_test_fault() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'fault'; END $$;
            CREATE TRIGGER nx_test_fault BEFORE INSERT ON audit_log FOR EACH ROW EXECUTE FUNCTION nx_test_fault();
            """).ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<Exception>(() => service.EnsureAsync(owner, account, Guid.CreateVersion7())).ConfigureAwait(true);
        _ = await Assert.ThrowsAnyAsync<Exception>(() => service.GiveSignInAsync(owner, bare, 1, Account("phuc@example.test"))).ConfigureAwait(true);
        _ = await Assert.ThrowsAnyAsync<Exception>(() => service.MergeAsync(owner, kept, 1, going, 1)).ConfigureAwait(true);

        Assert.Equal(before, await this.SnapshotAsync(organization).ConfigureAwait(true));
    }

    [Theory]
    [InlineData("ensure")]
    [InlineData("merge")]
    [InlineData("signin")]
    public async Task AtTheSameTimeAsAnErasureOrANewLink_NoDeadlockAndNoLinkToAnErasedAccount(string operation)
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        StaffRecordService service = this.Service();
        RequestContext owner = Caller(organization, "owner");

        for (int round = 0; round < 12; round++)
        {
            Guid account = await this.MemberAsync(organization, "Vòng", $"vong{round}@example.test").ConfigureAwait(true);
            Guid linked = await this.RecordAsync(organization, "Có", operation == "merge" ? account : null).ConfigureAwait(true);
            Guid bare = await this.RecordAsync(organization, "Trống").ConfigureAwait(true);
            if (operation == "signin")
            {
                // The record had this account; it is erased while a new one is given.
                await this.ExecAsync($"UPDATE staff_record SET member_id = '{account}' WHERE id = '{bare}'").ConfigureAwait(true);
            }

            List<Task> race =
            [
                this.EraseThroughStoreAsync(organization, account),
                operation switch
                {
                    "ensure" => service.EnsureAsync(owner, account, Guid.CreateVersion7()),
                    "merge" => service.MergeAsync(owner, bare, 1, linked, 1),
                    _ => service.GiveSignInAsync(owner, bare, 1, Account($"moi{round}@example.test")),
                },
            ];
            if (operation != "signin")
            {
                race.Add(service.WriteAsync(owner, bare, 1, new SetStaffAccountCommand(account)));
            }

            await Task.WhenAll(race).WaitAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(true);
            Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM staff_record WHERE member_id = '{account}'").ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task ContactEmail_IsSavedTrimmedCheckedHeld_AndGoesWithAnErasureAfterALeavingDate()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        StaffRecordService service = this.Service();
        RequestContext owner = Caller(organization, "owner");
        Guid record = Guid.CreateVersion7();
        Assert.Equal(OpStatus.Invalid, await service.CreateAsync(owner, record, "Sơn", "not an address").ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.CreateAsync(owner, record, "Sơn", "  Son@Example.TEST ").ConfigureAwait(true));
        Assert.Equal("son@example.test", await this.EmailAsync(record).ConfigureAwait(true));

        SaveStaffPersonalCommand personal = new("Sơn", MemberGender.Male, 0, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, "moi@example.test");
        Assert.Equal(OpStatus.Invalid, await service.WriteAsync(owner, record, 1, personal with { Email = "x@" }).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.WriteAsync(owner, record, 1, personal).ConfigureAwait(true));
        Assert.Equal("moi@example.test", await this.EmailAsync(record).ConfigureAwait(true));

        await this.ExecAsync($"UPDATE organization SET legal_hold = true WHERE id = '{organization.Id.Value}'").ConfigureAwait(true);
        Assert.Equal(OpStatus.Conflict, await service.WriteAsync(owner, record, 2, personal with { Email = string.Empty }).ConfigureAwait(true));
        await this.ExecAsync($"UPDATE organization SET legal_hold = false WHERE id = '{organization.Id.Value}'").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await service.WriteAsync(owner, record, 2, personal with { Email = " " }).ConfigureAwait(true));
        Assert.Equal(string.Empty, await this.EmailAsync(record).ConfigureAwait(true));

        Guid stays = await this.MemberAsync(organization, "Ở Lại", "olai@example.test").ConfigureAwait(true);
        Guid stayRecord = await this.RecordAsync(organization, "Ở Lại", stays, "giu@example.test").ConfigureAwait(true);
        Guid leaves = await this.MemberAsync(organization, "Nghỉ", "nghi@example.test").ConfigureAwait(true);
        Guid leftRecord = await this.RecordAsync(organization, "Nghỉ", leaves, "bo@example.test").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE staff_record SET leaving_date = date '2026-01-01' WHERE id = '{leftRecord}'").ConfigureAwait(true);
        await this.EraseThroughStoreAsync(organization, stays).ConfigureAwait(true);
        await this.EraseThroughStoreAsync(organization, leaves).ConfigureAwait(true);
        Assert.Equal("giu@example.test", await this.EmailAsync(stayRecord).ConfigureAwait(true));
        Assert.Equal(string.Empty, await this.EmailAsync(leftRecord).ConfigureAwait(true));
    }

    [Fact]
    public async Task AuditList_WithoutTheRecordRight_HasNoRecordIdOrDetail_AndGiveSignInReadsLikeProvisionMember()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        StaffRecordService service = this.Service();
        RequestContext owner = Caller(organization, "owner");
        List<Guid> records = [];
        for (int i = 0; i < 6; i++)
        {
            Guid record = Guid.CreateVersion7();
            Assert.Equal(OpStatus.Ok, await service.CreateAsync(owner, record, $"Hồ sơ {i}", string.Empty).ConfigureAwait(true));
            Assert.Equal(OpStatus.Ok, (await service.GiveSignInAsync(owner, record, 1, Account($"hs{i}@example.test")).ConfigureAwait(true)).Status);
            records.Add(record);
        }

        AuditLogService log = new(new PostgresAuditLogReader(_runtime));
        async Task<List<AuditLogListItem>> ReadAllAsync(RequestContext caller)
        {
            List<AuditLogListItem> rows = [];
            Guid? before = null;
            while (true)
            {
                (OpStatus status, IReadOnlyList<AuditLogListItem> items, bool hasMore, _) = await log.ListAsync(caller, new AuditLogQuery { Limit = 4, BeforeId = before }).ConfigureAwait(false);
                Assert.Equal(OpStatus.Ok, status);
                rows.AddRange(items);
                if (!hasMore)
                {
                    return rows;
                }

                // Pages stay full while rows are left out between them.
                Assert.Equal(4, items.Count);
                before = items[^1].Entry.Id;
            }
        }

        List<AuditLogListItem> blind = await ReadAllAsync(Caller(organization, "admin")).ConfigureAwait(true);
        List<AuditLogListItem> seeing = await ReadAllAsync(owner).ConfigureAwait(true);

        // Six creations and six accounts; the six rows that only tied an account to a record are left out.
        Assert.Equal(12, blind.Count);
        Assert.Equal(18, seeing.Count);
        Assert.All(blind.Where(static r => r.Entry.Action == AuditAction.StaffRecordCreated), static r =>
        {
            Assert.Null(r.Entry.TargetId);
            Assert.Null(r.Entry.DetailJson);
        });
        Assert.DoesNotContain(blind, static r => r.Entry.Action == AuditAction.StaffRecordChanged);
        Assert.Equal(records.Order(), seeing.Where(static r => r.Entry.Action == AuditAction.StaffRecordChanged).Select(static r => r.Entry.TargetId!.Value).Order());
    }

    // Not a timing assertion: it prints the plans the pull request reports, and holds the page to its size.
    [Fact]
    public async Task ListPeople_With5000People_PrintsItsPlans()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        await this.BulkAsync(organization, 5000).ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO staff_retention (organization_id, months) VALUES ('{organization.Id.Value}', 12); ANALYZE").ConfigureAwait(true);

        Type type = typeof(PostgresStaffRecordStore).Assembly.GetType("Nx.Infrastructure.Persistence.Identity.StaffRecords.StaffRecordSql", throwOnError: true)!;
        string sql = (string)type.GetField("ListPeople", BindingFlags.Static | BindingFlags.NonPublic)!.GetRawConstantValue()!;
        (string Name, string Search, int SignIn, bool Middle)[] reads =
        [
            ("first page", string.Empty, 0, false),
            ("middle page", string.Empty, 0, true),
            ("search", "nguyen thi", 0, false),
            ("unseen 90 days", string.Empty, (int)PeopleSignInFilter.Unseen90Days, false),
            ("elevated", string.Empty, (int)PeopleSignInFilter.Elevated, false),
        ];
        foreach ((string name, string search, int signIn, bool middle) in reads)
        {
            using NpgsqlCommand command = _runtime.CreateCommand(
                $"SELECT set_config('nx.organization_id', '{organization.Id.Value}', false); EXPLAIN (ANALYZE, BUFFERS) " + Inline(sql, organization, search, signIn, middle));
            NpgsqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(true);
            await using (reader.ConfigureAwait(true))
            {
                Assert.True(await reader.NextResultAsync().ConfigureAwait(true));
                StringBuilder plan = new();
                while (await reader.ReadAsync().ConfigureAwait(true))
                {
                    _ = plan.AppendLine(reader.GetString(0));
                }

                _output.WriteLine($"== {name}\n{plan}");
                Assert.Contains("Execution Time", plan.ToString(), StringComparison.Ordinal);
                if (name == "first page")
                {
                    Assert.Contains("ix_staff_record_name", plan.ToString(), StringComparison.Ordinal);
                }
            }
        }
    }

    // The statement with its parameters written in, so that EXPLAIN takes it as sent.
    private static string Inline(string sql, Organization organization, string search, int signIn, bool middle)
    {
        string[] values =
        [
            $"'{organization.Id.Value}'::uuid", $"'{search}'::text", "false", "date '2026-06-15'", "false",
            "false", "0", "false", $"{signIn}::smallint", $"timestamptz '{Stamp(s_now)}'",
            "true", "false", "true", "NULL::uuid", "NULL::uuid",
            $"{SystemRoleCatalog.AdminPriority}", "false", "''::text", "NULL::uuid", "NULL::uuid[]",
            middle ? "'person 2'" : "NULL", middle ? "'00000000-0000-0000-0000-000000000000'::uuid" : "NULL", "NULL::uuid", "51",
        ];
        for (int i = values.Length; i > 0; i--)
        {
            sql = sql.Replace("$" + i.ToString(CultureInfo.InvariantCulture), values[i - 1], StringComparison.Ordinal);
        }

        return sql;
    }

    private static PeopleQuery Query(string search = "")
        => new(search, StaffEmploymentFilter.All, false, 0, false, PeopleSignInFilter.All, Guid.Empty, Guid.Empty, string.Empty, Guid.Empty, Guid.Empty);

    private PeopleFilter Full(PeopleQuery query)
        => new(
            query.Search, query.Employment, query.MissingOnly, query.ContractExpiringDays, query.RetentionOverOnly, query.SignIn,
            Guid.Empty, Guid.Empty, null, true, false, true, false, DateOnly.FromDateTime(s_now.UtcDateTime), s_now, 100_000);

    private static ProvisionMemberCommand Account(string email)
        => new() { Email = email, DisplayName = "Tài khoản thử", InitialPassword = Password };

    private static List<(Guid, Guid)> Sorted(IEnumerable<(Guid, Guid)> ids) => [.. ids.Order()];

    private static string Stamp(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);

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

    private MemberProvisioning Provisioning()
        => new(new PostgresMemberDirectory(_runtime), new PostgresOrganizationRoleStore(_runtime), new PostgresOrganizationStore(_runtime), _time);

    private PeopleService People()
        => new(new PostgresPeopleStore(_runtime), null, _time, NullLogger<PeopleService>.Instance);

    private StaffRecordService Service(IStaffRecordStore? store = null)
        => new(store ?? new PostgresStaffRecordStore(_runtime), null, this.Provisioning(), _time, NullLogger<StaffRecordService>.Instance);

    private MemberAccountService Accounts()
    {
        PostgresIdentityStores stores = new(_runtime);
        return new MemberAccountService(
            stores.Members, stores.Credentials, new PostgresOrganizationRoleStore(_runtime), stores.Sessions,
            new RoleChangeHarness.RecordingRealtime(), _time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), stores.Organizations);
    }

    private async Task<Organization> SeedOrganizationAsync()
    {
        OrganizationId id = OrganizationId.NewVersion7();
        Organization organization = new(id, Guid.CreateVersion7());
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{id.Value}', 'o-{id.Value:N}', 'Organization', 1)").ConfigureAwait(false);
        await new PostgresOrganizationRoleStore(_runtime)
            .EnsureSystemRolesSeededAsync(id, SystemRoleCatalog.CreateSystemRoles(id, s_now))
            .ConfigureAwait(false);
        await this.InsertMemberAsync(organization, organization.Actor, "Quản trị", "chu@example.test", MemberStatus.Active, s_now).ConfigureAwait(false);
        return organization;
    }

    private async Task<Guid> MemberAsync(
        Organization organization,
        string name,
        string email,
        MemberStatus status = MemberStatus.Active,
        DateTimeOffset? lastSeen = null)
    {
        Guid id = Guid.CreateVersion7();
        await this.InsertMemberAsync(organization, id, name, email, status, lastSeen).ConfigureAwait(false);
        return id;
    }

    private Task InsertMemberAsync(Organization organization, Guid id, string name, string email, MemberStatus status, DateTimeOffset? lastSeen)
        => this.ExecAsync(
            $"""
            INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, last_seen_at)
            VALUES ('{organization.Id.Value}', '{id}', '{name}', '{email.ToLowerInvariant()}', 1, {(int)status},
                    {(lastSeen is { } seen ? "'" + Stamp(seen) + "'" : "NULL")})
            """);

    private async Task<Guid> RecordAsync(Organization organization, string name, Guid? account = null, string email = "")
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO staff_record (organization_id, id, name, member_id, email, created_at, updated_at)
            VALUES ('{organization.Id.Value}', '{id}', '{name}', {(account is { } a ? "'" + a + "'" : "NULL")}, '{email.ToLowerInvariant()}', now(), now())
            """).ConfigureAwait(false);
        return id;
    }

    private async Task<Guid> RoleAsync(Organization organization, string slug, int priority, params string[] permissions)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO organization_role (organization_id, id, slug, display_name, priority, authority_tier, permissions)
            VALUES ('{organization.Id.Value}', '{id}', '{slug}', '{slug}', {priority}, {(int)PermissionLevel.USER},
                    '{'{'}{string.Join(',', permissions)}{'}'}')
            """).ConfigureAwait(false);
        return id;
    }

    private Task GrantAsync(Organization organization, Guid member, Guid role, DateTimeOffset? expires)
        => this.ExecAsync(
            $"""
            INSERT INTO member_role (organization_id, member_id, role_id, expires_at)
            VALUES ('{organization.Id.Value}', '{member}', '{role}', {(expires is { } e ? "'" + Stamp(e) + "'" : "NULL")})
            """);

    private Task EraseAsync(Organization organization, Guid member)
        => this.EraseThroughStoreAsync(organization, member);

    private Task EraseThroughStoreAsync(Organization organization, Guid member)
        => new PostgresDataSubjectErasureStore(_runtime).ScrubMemberAsync(
            organization.Id,
            new MemberId(member),
            s_now,
            1,
            (_, _) => AuditLogEntry.Create(organization.Id, null, AuditAction.StaffRecordChanged, s_now));

    private Task FillAsync(Organization organization, Guid record, string filled)
    {
        string key = $"'{organization.Id.Value}', '{record}', gen_random_uuid()";
        return this.ExecAsync(filled switch
        {
            "contract" => $"INSERT INTO staff_contract (organization_id, record_id, id, contract_type, number, signing_date) VALUES ({key}, 2, 'HD', current_date)",
            "pay" => $"INSERT INTO staff_pay (organization_id, record_id, id, effective_date, pay_grade) VALUES ({key}, current_date, 'A')",
            "event" => $"INSERT INTO staff_event (organization_id, record_id, id, kind, event_date, text) VALUES ({key}, 1, current_date, 'T')",
            "year" => $"INSERT INTO staff_year (organization_id, record_id, id, year, days_off_tenths, overtime_tenths) VALUES ({key}, 2026, 0, 0)",
            "file" => $"""
                INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status)
                VALUES ('{organization.Id.Value}', '{record}', '{organization.Actor}', 8, 'k/{record:N}', 'f.pdf', 'application/pdf', 1, 2);
                INSERT INTO staff_record_file (organization_id, record_id, id, object_id, kind, name, uploader_id, created_at)
                VALUES ({key}, '{record}', 1, 'f.pdf', '{organization.Actor}', now())
                """,
            "manager" => $"INSERT INTO staff_record (organization_id, id, name, manager_record_id, created_at, updated_at) VALUES ('{organization.Id.Value}', gen_random_uuid(), 'Dưới quyền', '{record}', now(), now())",
            _ => $"UPDATE staff_record SET {filled} WHERE id = '{record}'",
        });
    }

    private async Task WaitForAdvisoryWaiterAsync()
    {
        using CancellationTokenSource stop = new(TimeSpan.FromSeconds(30));
        while (await this.ScalarAsync<long>("SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted").ConfigureAwait(false) == 0)
        {
            await Task.Delay(20, stop.Token).ConfigureAwait(false);
        }
    }

    private Task<string> SnapshotAsync(Organization organization)
        => this.ScalarAsync<string>(
            $"""
            SELECT concat_ws('|',
                (SELECT string_agg(concat_ws(',', id, member_id, version), ';' ORDER BY id) FROM staff_record WHERE organization_id = '{organization.Id.Value}'),
                (SELECT count(*) FROM member WHERE organization_id = '{organization.Id.Value}'),
                (SELECT count(*) FROM member_role WHERE organization_id = '{organization.Id.Value}'))
            """);

    private Task BulkAsync(Organization organization, int count)
        => this.ExecAsync(
            $"""
            INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, last_seen_at, must_change_password)
            SELECT '{organization.Id.Value}', gen_random_uuid(), CASE WHEN g % 50 = 0 THEN 'Nguyễn Thị Đặng' ELSE 'Person ' || (g % 40) END,
                   'p' || g || '@example.test', 1, CASE WHEN g % 7 = 0 THEN {(int)MemberStatus.Disabled} ELSE {(int)MemberStatus.Active} END,
                   CASE WHEN g % 11 = 0 THEN NULL ELSE timestamptz '{Stamp(s_now)}' - make_interval(days => g % 120) END, g % 13 = 0
            FROM generate_series(1, {count}) g;
            INSERT INTO staff_record (organization_id, id, member_id, name, leaving_date, created_at, updated_at)
            SELECT organization_id, gen_random_uuid(), CASE WHEN substr(email_normalized, 2, 1) IN ('1', '2', '3') THEN id END,
                   display_name, CASE WHEN substr(email_normalized, 2, 1) = '3' THEN date '2020-01-01' END, now(), now()
            FROM member WHERE organization_id = '{organization.Id.Value}' AND substr(email_normalized, 2, 1) IN ('1', '2', '3', '4', '5');
            INSERT INTO staff_contract (organization_id, record_id, id, contract_type, number, signing_date, expiry)
            SELECT organization_id, id, gen_random_uuid(), 2, 'C', date '2026-01-01', date '2026-07-01'
            FROM staff_record WHERE organization_id = '{organization.Id.Value}' AND name LIKE 'Person 1%';
            INSERT INTO member_role (organization_id, member_id, role_id, expires_at)
            SELECT m.organization_id, m.id, r.id, CASE WHEN m.display_name LIKE '%2' THEN timestamptz '{Stamp(s_now.AddDays(3))}' END
            FROM member m JOIN organization_role r ON r.organization_id = m.organization_id AND r.slug = '{SystemRoleCatalog.AdminSlug}'
            WHERE m.organization_id = '{organization.Id.Value}' AND m.display_name LIKE 'Person 1_';
            """);

    private Task<long> MembersAsync(Organization organization)
        => this.ScalarAsync<long>($"SELECT count(*) FROM member WHERE organization_id = '{organization.Id.Value}'");

    private Task<long> VersionAsync(Guid record)
        => this.ScalarAsync<long>($"SELECT version FROM staff_record WHERE id = '{record}'");

    private Task<string> EmailAsync(Guid record)
        => this.ScalarAsync<string>($"SELECT email FROM staff_record WHERE id = '{record}'");

    private Task<long> AuditsAsync(AuditAction action)
        => this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE action = {(int)action}");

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
}

/// <summary>A staff record store that runs a change just before its first write of an account, as another administrator would.</summary>
public class ChangingStaffRecordStore : DispatchProxy
{
    private IStaffRecordStore _inner = null!;
    private Func<Task> _change = null!;

    /// <summary>How often the write was asked for.</summary>
    public int Writes { get; private set; }

    /// <summary>Wraps <paramref name="inner"/>.</summary>
    public static (IStaffRecordStore Store, ChangingStaffRecordStore Proxy) Around(IStaffRecordStore inner, Func<Task> change)
    {
        IStaffRecordStore store = Create<IStaffRecordStore, ChangingStaffRecordStore>();
        ChangingStaffRecordStore proxy = (ChangingStaffRecordStore)(object)store;
        proxy._inner = inner;
        proxy._change = change;
        return (store, proxy);
    }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        return targetMethod.Name == nameof(IStaffRecordStore.GiveSignInAsync)
            ? this.AfterChangeAsync(targetMethod, args)
            : targetMethod.Invoke(_inner, args);
    }

    private async Task<OpStatus?> AfterChangeAsync(MethodInfo method, object?[]? args)
    {
        if (this.Writes++ == 0)
        {
            await _change().ConfigureAwait(false);
        }

        return await ((Task<OpStatus?>)method.Invoke(_inner, args)!).ConfigureAwait(false);
    }
}
