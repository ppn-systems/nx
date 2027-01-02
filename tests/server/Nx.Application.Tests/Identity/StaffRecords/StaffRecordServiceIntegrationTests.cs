// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.People;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.People;
using Nx.Application.Identity.StaffRecords;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.People;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.StaffRecords;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Infrastructure.Persistence.Identity.Roles;
using Nx.Infrastructure.Persistence.Identity.StaffRecords;
using Nx.Infrastructure.Security;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.StaffRecords;

[Trait("Category", "Integration")]
public sealed class StaffRecordServiceIntegrationTests : IAsyncLifetime
{
    private const string IdNumber = "SENTINELID001";
    private const string TaxCode = "SENTINELTAX02";
    private const string Account = "SENTINELACC03";
    private const long Salary = 987_654_321_123;
    private const string PersonName = "Nguyễn Thị Đặng";

    private readonly PostgresTestDatabase _postgres = new();
    private readonly ListLogger _log = new();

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
        _protectors.ForEach(static p => p.Dispose());
    }

    [Theory]
    [InlineData("owner", true, true, true, true)]
    [InlineData("admin", false, false, false, true)]
    [InlineData("auditor", false, false, false, false)]
    [InlineData("member", false, false, false, false)]
    [InlineData("hr:", false, false, false, false)]
    [InlineData("hr:read", true, false, false, false)]
    [InlineData("hr:manage", false, false, false, false)]
    [InlineData("hr:reveal", false, false, false, false)]
    [InlineData("hr:read,manage", true, true, false, false)]
    [InlineData("hr:read,reveal", true, false, true, false)]
    [InlineData("hr:manage,reveal", false, false, false, false)]
    [InlineData("hr:read,manage,reveal", true, true, true, false)]
    [InlineData("admin+hr:read,manage,reveal", true, true, true, true)]
    [InlineData("admin+hr:read", true, false, false, true)]
    public async Task EveryOperation_IsDecidedByTheNodesAndForDeletionTheRank(string who, bool read, bool manage, bool reveal, bool rank)
    {
        ArgumentNullException.ThrowIfNull(who);
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        StaffRecordService service = this.Service();
        Guid record = await this.CreateAsync(organization, service).ConfigureAwait(true);
        RequestContext caller = Caller(organization, who);
        await this.ExecAsync($"UPDATE member SET status = 2 WHERE id = '{organization.Member}'").ConfigureAwait(true);

        static OpStatus Expected(bool allowed) => allowed ? OpStatus.Ok : OpStatus.Forbidden;

        // A system role reads the accounts; a role of staff nodes alone holds neither that right nor, without "read", this one.
        PeopleOutcome people = await this.People().ListPeopleAsync(caller, Query()).ConfigureAwait(true);
        Assert.Equal(Expected(read || !who.StartsWith("hr:", StringComparison.Ordinal)), people.Status);
        if (!read && people.Status == OpStatus.Ok)
        {
            Assert.NotEmpty(people.Rows);
            Assert.All(people.Rows, static row => Assert.Equal(Guid.Empty, row.RecordId));
        }

        Assert.Equal(Expected(read), (await service.GetAsync(caller, record).ConfigureAwait(true)).Status);
        Assert.Equal(Expected(read), (await service.GetRetentionAsync(caller).ConfigureAwait(true)).Status);
        Assert.Equal(Expected(manage), await service.CreateAsync(caller, Guid.CreateVersion7(), "B", string.Empty).ConfigureAwait(true));
        Assert.Equal(Expected(manage), await service.WriteAsync(caller, record, 1, Leaving(0)).ConfigureAwait(true));
        Assert.Equal(reveal ? OpStatus.NotFound : OpStatus.Forbidden, (await service.RevealAsync(caller, record, StaffProtectedField.IdNumber).ConfigureAwait(true)).Status);
        Assert.Equal(Expected(manage && rank), await service.SetRetentionAsync(caller, 12).ConfigureAwait(true));
        Assert.Equal(Expected(manage && rank), await service.DeleteAsync(caller, record, 1).ConfigureAwait(true));
    }

    [Fact]
    public async Task AnotherOrganization_NeitherSeesNorChangesARecord()
    {
        Organization a = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Organization b = await this.SeedOrganizationAsync().ConfigureAwait(true);
        StaffRecordService service = this.Service();
        Guid record = await this.FillAsync(a, service).ConfigureAwait(true);
        RequestContext other = Caller(b, "owner");

        Assert.DoesNotContain((await this.People().ListPeopleAsync(other, Query()).ConfigureAwait(true)).Rows, r => r.RecordId == record);
        Assert.Equal(OpStatus.NotFound, (await service.GetAsync(other, record).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, await service.WriteAsync(other, record, 1, Leaving(0)).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, (await service.RevealAsync(other, record, StaffProtectedField.IdNumber).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, await service.DeleteAsync(other, record, 1).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.SetRetentionAsync(Caller(a, "owner"), 6).ConfigureAwait(true));
        Assert.Equal(0, (await service.GetRetentionAsync(other).ConfigureAwait(true)).Months);

        // The same client-made id in another organization is another record; a foreign account cannot be linked.
        Assert.Equal(OpStatus.Ok, await service.CreateAsync(other, record, "Other", string.Empty).ConfigureAwait(true));
        Assert.Equal("Other", (await service.GetAsync(other, record).ConfigureAwait(true)).Aggregate!.Record.Name);
        Assert.Equal(OpStatus.NotFound, await service.WriteAsync(other, record, 1, new SetStaffAccountCommand(a.Member)).ConfigureAwait(true));

        // Asking by account names the record of the caller's organization and nobody of another one.
        await this.ExecAsync($"UPDATE staff_record SET member_id = '{a.Member}' WHERE organization_id = '{a.Id.Value}' AND id = '{record}'").ConfigureAwait(true);
        PeopleQuery byAccount = Query() with { AccountMemberId = a.Member };
        Assert.Equal(record, Assert.Single((await this.People().ListPeopleAsync(Caller(a, "owner"), byAccount).ConfigureAwait(true)).Rows).RecordId);
        PeopleOutcome foreign = await this.People().ListPeopleAsync(other, byAccount).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, foreign.Status);
        Assert.Empty(foreign.Rows);
    }

    [Fact]
    public async Task WithoutTheKeyOrWithAnotherOne_RecordsWorkAndProtectedValuesAreUnavailableWithoutAnAuditRow()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        RequestContext owner = Caller(organization, "owner");
        StaffRecordService first = this.Service();
        Guid record = await this.FillAsync(organization, first).ConfigureAwait(true);
        Guid empty = await this.CreateAsync(organization, first).ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, (await first.RevealAsync(owner, empty, StaffProtectedField.TaxCode).ConfigureAwait(true)).Status);

        foreach ((StaffRecordService service, PeopleService people, StaffProtectionState state) in new[]
        {
            (this.Service(key: null), this.People(key: null), StaffProtectionState.NoKey),
            (this.Service(key: 2), this.People(key: 2), StaffProtectionState.WrongKey),
        })
        {
            Assert.Equal(state, (await people.ListPeopleAsync(owner, Query()).ConfigureAwait(true)).Protection);
            Assert.Equal(state, (await service.GetAsync(owner, record).ConfigureAwait(true)).Protection);
            Assert.Equal(OpStatus.Unavailable, (await service.RevealAsync(owner, record, StaffProtectedField.IdNumber).ConfigureAwait(true)).Status);
            long version = await this.VersionAsync(empty).ConfigureAwait(true);
            Assert.Equal(OpStatus.Unavailable, await service.WriteAsync(owner, empty, version, Papers(StaffValueAction.Set)).ConfigureAwait(true));
            Assert.Equal(OpStatus.Ok, await service.WriteAsync(owner, empty, version, Personal(state.ToString())).ConfigureAwait(true));
        }

        Assert.Equal(0L, await this.AuditCountAsync(AuditAction.StaffValueRevealed).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM staff_record WHERE id = '{empty}' AND id_number IS NOT NULL").ConfigureAwait(true));

        // A damaged value: Unavailable, the proof of the attempt stays, the log names ids only.
        await this.ExecAsync($"UPDATE staff_record SET id_number = set_byte(id_number, length(id_number) - 1, (get_byte(id_number, length(id_number) - 1) + 1) % 256) WHERE id = '{record}'").ConfigureAwait(true);
        Assert.Equal(OpStatus.Unavailable, (await first.RevealAsync(owner, record, StaffProtectedField.IdNumber).ConfigureAwait(true)).Status);
        Assert.Equal(1L, await this.AuditCountAsync(AuditAction.StaffValueRevealed).ConfigureAwait(true));
        Assert.DoesNotContain(IdNumber, _log.Text, StringComparison.Ordinal);

        // The operator removes the check value: a new key stores again, and the earlier values stay unreadable.
        await this.ExecAsync("DELETE FROM staff_key_check").ConfigureAwait(true);
        StaffRecordService renewed = this.Service(key: 2);
        Assert.Equal(OpStatus.Ok, await renewed.WriteAsync(owner, empty, await this.VersionAsync(empty).ConfigureAwait(true), Papers(StaffValueAction.Set)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Unavailable, (await renewed.RevealAsync(owner, record, StaffProtectedField.TaxCode).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Reveal_WhenTheAuditRowCannotBeWritten_GivesNoValue()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        StaffRecordService service = this.Service();
        Guid record = await this.FillAsync(organization, service).ConfigureAwait(true);
        await this.ExecAsync("REVOKE INSERT ON audit_log FROM nx_app").ConfigureAwait(true);

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.RevealAsync(Caller(organization, "owner"), record, StaffProtectedField.IdNumber)).ConfigureAwait(true);

        Assert.Null(error.InnerException);
        Assert.DoesNotContain(IdNumber, error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(20260601)]
    public async Task ErasingTheLinkedAccount_CutsTheLinkAndKeepsTheRecord(int leavingDate)
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        RequestContext owner = Caller(organization, "owner");
        StaffRecordService service = this.Service();
        Guid record = await this.FillAsync(organization, service).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await service.WriteAsync(owner, record, await this.VersionAsync(record).ConfigureAwait(true), new SetStaffAccountCommand(organization.Member)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.WriteAsync(owner, record, await this.VersionAsync(record).ConfigureAwait(true), Leaving(leavingDate)).ConfigureAwait(true));
        StaffRecord before = (await service.GetAsync(owner, record).ConfigureAwait(true)).Aggregate!.Record;
        PostgresDataSubjectErasureStore erasure = new(_runtime);

        _ = await erasure.ScrubMemberAsync(organization.Id, new MemberId(organization.Member), DateTimeOffset.UtcNow, 1, NoStaffFiles.Deleted).ConfigureAwait(true);
        _ = await erasure.ScrubMemberAsync(organization.Id, new MemberId(organization.Member), DateTimeOffset.UtcNow, 1, NoStaffFiles.Deleted).ConfigureAwait(true);

        StaffRecord after = (await service.GetAsync(owner, record).ConfigureAwait(true)).Aggregate!.Record;
        StaffRecord expected = before with { MemberId = null, Version = before.Version + 1 };
        if (leavingDate != 0)
        {
            expected = expected with { Phone = string.Empty, EmergencyName = string.Empty, EmergencyRelation = string.Empty, EmergencyPhone = string.Empty };
        }

        Assert.Equal(expected with { IdNumber = null, TaxCode = null, AccountNumber = null }, after with { IdNumber = null, TaxCode = null, AccountNumber = null });
        Assert.Equal(before.TaxCode, after.TaxCode);
        Assert.Equal(before.AccountNumber, after.AccountNumber);
        Assert.Equal(OpStatus.NotFound, await service.WriteAsync(owner, record, after.Version, new SetStaffAccountCommand(organization.Member)).ConfigureAwait(true));
    }

    [Fact]
    public async Task LinkingWhileTheAccountIsErased_NeverLeavesARecordOnAnErasedAccount()
    {
        StaffRecordService service = this.Service();
        PostgresDataSubjectErasureStore erasure = new(_runtime);
        for (int i = 0; i < 20; i++)
        {
            Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
            Guid record = await this.CreateAsync(organization, service).ConfigureAwait(true);

            Task<OpStatus> link = service.WriteAsync(Caller(organization, "owner"), record, 1, new SetStaffAccountCommand(organization.Member));
            Task erase = erasure.ScrubMemberAsync(organization.Id, new MemberId(organization.Member), DateTimeOffset.UtcNow, 1, NoStaffFiles.Deleted);
            await Task.WhenAll(link, erase).ConfigureAwait(true);

            Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM staff_record WHERE organization_id = '{organization.Id.Value}' AND member_id IS NOT NULL").ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Versions_CodesAndAccounts_AreOnePerRecord()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        RequestContext owner = Caller(organization, "owner");
        StaffRecordService service = this.Service();
        Guid first = await this.CreateAsync(organization, service).ConfigureAwait(true);
        Guid second = await this.CreateAsync(organization, service).ConfigureAwait(true);
        // The same request again is done; the same id with another name or e-mail is somebody else's request.
        Assert.Equal(OpStatus.Ok, await service.CreateAsync(owner, first, PersonName, string.Empty).ConfigureAwait(true));
        Assert.Equal(OpStatus.Conflict, await service.CreateAsync(owner, first, "Again", string.Empty).ConfigureAwait(true));
        Assert.Equal(OpStatus.Conflict, await service.CreateAsync(owner, first, PersonName, "again@example.test").ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync<long>("SELECT count(*) FROM staff_record").ConfigureAwait(true));

        OpStatus[] both = await Task.WhenAll(
            service.WriteAsync(owner, first, 1, Personal("One")),
            service.WriteAsync(owner, first, 1, Personal("Two"))).ConfigureAwait(true);
        Assert.Equal([OpStatus.Ok, OpStatus.Stale], both.Order());

        Assert.Equal(OpStatus.Ok, await service.WriteAsync(owner, first, 2, Work("NV1", start: 0)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Conflict, await service.WriteAsync(owner, second, 1, Work("nv1", start: 0)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.WriteAsync(owner, first, 3, new SetStaffAccountCommand(organization.Member)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Conflict, await service.WriteAsync(owner, second, 1, new SetStaffAccountCommand(organization.Member)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.WriteAsync(owner, first, 4, Work("NV1", start: 0, manager: first)).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.WriteAsync(owner, first, 4, Work("NV1", start: 0, manager: Guid.CreateVersion7())).ConfigureAwait(true));
    }

    [Fact]
    public async Task Deletion_NeedsTheTermToBeOverOrAMistake_AndLegalHoldStopsIt()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        RequestContext owner = Caller(organization, "owner");
        StaffRecordService service = this.Service();

        // Once a start date, a leaving date or a row was saved, removing it again does not make the record a mistake.
        Guid started = await this.CreateAsync(organization, service).ConfigureAwait(true);
        await this.WriteAsync(owner, service, started, Work(string.Empty, start: 20200101)).ConfigureAwait(true);
        await this.WriteAsync(owner, service, started, Work(string.Empty, start: 0)).ConfigureAwait(true);
        Guid left = await this.CreateAsync(organization, service).ConfigureAwait(true);
        await this.WriteAsync(owner, service, left, Leaving(20200101)).ConfigureAwait(true);
        await this.WriteAsync(owner, service, left, Leaving(0)).ConfigureAwait(true);
        Guid contracted = await this.CreateAsync(organization, service).ConfigureAwait(true);
        Guid row = Guid.CreateVersion7();
        await this.WriteAsync(owner, service, contracted, Contract(row, 20200101)).ConfigureAwait(true);
        await this.WriteAsync(owner, service, contracted, new DeleteStaffRowCommand(StaffRowKind.Contract, row)).ConfigureAwait(true);
        foreach (Guid kept in new[] { started, left, contracted })
        {
            Assert.Equal(OpStatus.Conflict, await service.DeleteAsync(owner, kept, await this.VersionAsync(kept).ConfigureAwait(true)).ConfigureAwait(true));
        }

        // Left long ago: refused without a term, allowed after it, and the reports keep no manager link.
        Guid gone = await this.CreateAsync(organization, service).ConfigureAwait(true);
        await this.WriteAsync(owner, service, gone, Leaving(20200131)).ConfigureAwait(true);
        Guid report = await this.CreateAsync(organization, service).ConfigureAwait(true);
        await this.WriteAsync(owner, service, report, Work(string.Empty, start: 0, manager: gone)).ConfigureAwait(true);
        Assert.Equal(OpStatus.Conflict, await service.DeleteAsync(owner, gone, 2).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.SetRetentionAsync(owner, 1200).ConfigureAwait(true));
        Assert.Equal(OpStatus.Conflict, await service.DeleteAsync(owner, gone, 2).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.SetRetentionAsync(owner, 12).ConfigureAwait(true));

        // Legal hold: no record, no row, no emptied value; corrections stay possible.
        Guid held = await this.FillAsync(organization, service).ConfigureAwait(true);
        await this.ExecAsync("UPDATE organization SET legal_hold = true").ConfigureAwait(true);
        long version = await this.VersionAsync(held).ConfigureAwait(true);
        Guid heldRow = await this.ScalarAsync<Guid>($"SELECT id FROM staff_contract WHERE record_id = '{held}'").ConfigureAwait(true);
        Assert.Equal(OpStatus.Conflict, await service.DeleteAsync(owner, gone, 2).ConfigureAwait(true));
        Assert.Equal(OpStatus.Conflict, await service.WriteAsync(owner, held, version, new DeleteStaffRowCommand(StaffRowKind.Contract, heldRow)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Conflict, await service.WriteAsync(owner, held, version, Papers(StaffValueAction.Clear)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Conflict, await service.WriteAsync(owner, held, version, Personal(PersonName, phone: string.Empty)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.WriteAsync(owner, held, version, Personal("Corrected", phone: "0000")).ConfigureAwait(true));
        await this.ExecAsync("UPDATE organization SET legal_hold = false").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.DeleteAsync(owner, gone, 2).ConfigureAwait(true));
        Assert.Equal(Guid.Empty, (await service.GetAsync(owner, report).ConfigureAwait(true)).Aggregate!.Record.ManagerRecordId ?? Guid.Empty);
        string detail = await this.ScalarAsync<string>($"SELECT detail_json::text FROM audit_log WHERE action = {(int)AuditAction.StaffRecordDeleted}").ConfigureAwait(true);
        Assert.Contains("20200131", detail, StringComparison.Ordinal);
        Assert.Contains("12", detail, StringComparison.Ordinal);

        Guid mistake = await this.CreateAsync(organization, service).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await service.DeleteAsync(owner, mistake, 1).ConfigureAwait(true));
    }

    [Fact]
    public async Task List_EachMissingFieldAloneMarksARecord_AndEveryFilterPagesToTheFullCount()
    {
        Organization organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        RequestContext owner = Caller(organization, "owner");
        StaffRecordService service = this.Service();
        Guid complete = await this.FillAsync(organization, service).ConfigureAwait(true);
        Assert.Equal(StaffMissingFields.None, (await this.RowAsync(owner, complete).ConfigureAwait(true)).Missing);

        (StaffMissingFields Field, string Sql)[] cases =
        [
            (StaffMissingFields.Gender, "UPDATE staff_record SET gender = 0"),
            (StaffMissingFields.BirthDate, "UPDATE staff_record SET birth_date = NULL"),
            (StaffMissingFields.Nationality, "UPDATE staff_record SET nationality = ''"),
            (StaffMissingFields.Residence, "UPDATE staff_record SET residence = ''"),
            (StaffMissingFields.IdNumber, "UPDATE staff_record SET id_number = NULL"),
            (StaffMissingFields.Qualification, "UPDATE staff_record SET qualification = ''"),
            (StaffMissingFields.Position, "UPDATE staff_record SET position = ''"),
            (StaffMissingFields.Contract, "DELETE FROM staff_contract"),
            (StaffMissingFields.StartDate, "UPDATE staff_record SET start_date = NULL"),
            (StaffMissingFields.SocialInsurance, "UPDATE staff_record SET social_insurance = 0"),
            (StaffMissingFields.Salary, "UPDATE staff_pay SET salary = NULL"),
        ];
        foreach ((StaffMissingFields field, string sql) in cases)
        {
            Guid record = await this.FillAsync(organization, service).ConfigureAwait(true);
            string key = sql.Contains("staff_record", StringComparison.Ordinal) ? "id" : "record_id";
            await this.ExecAsync($"{sql} WHERE {key} = '{record}'").ConfigureAwait(true);
            Assert.Equal(field, (await this.RowAsync(owner, record).ConfigureAwait(true)).Missing);
            Assert.Equal(field, (await service.GetAsync(owner, record).ConfigureAwait(true)).Aggregate!.Missing);
        }

        // 130 more, over three pages: every third left long ago, every fourth with a contract that ends soon, and two
        // contracts signed on one day, of which the one without an end counts as the later.
        await this.BulkAsync(organization, 130).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await service.SetRetentionAsync(owner, 12).ConfigureAwait(true));
        Guid tied = await this.CreateAsync(organization, service).ConfigureAwait(true);
        await this.WriteAsync(owner, service, tied, Contract(Guid.CreateVersion7(), 20260101, expiry: Day(10))).ConfigureAwait(true);
        await this.WriteAsync(owner, service, tied, Contract(Guid.CreateVersion7(), 20260101, expiry: 0)).ConfigureAwait(true);
        Assert.Null((await this.RowAsync(owner, tied).ConfigureAwait(true)).ContractExpiry);

        const string left = "leaving_date <= current_date";
        const string latest = "(SELECT c.expiry FROM staff_contract c WHERE c.record_id = r.id AND c.contract_id IS NULL ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST LIMIT 1)";
        await this.AssertPagesAsync(owner, Query(), "true").ConfigureAwait(true);
        await this.AssertPagesAsync(owner, Query() with { Employment = StaffEmploymentFilter.Left }, left).ConfigureAwait(true);
        await this.AssertPagesAsync(owner, Query() with { Employment = StaffEmploymentFilter.Working }, "leaving_date IS NULL OR leaving_date > current_date").ConfigureAwait(true);
        await this.AssertPagesAsync(owner, Query() with { ContractExpiringDays = 30 }, $"{latest} <= current_date + 30 AND (leaving_date IS NULL OR leaving_date > current_date)").ConfigureAwait(true);
        await this.AssertPagesAsync(owner, Query() with { RetentionOverOnly = true }, "leaving_date + interval '12 months' < current_date").ConfigureAwait(true);
        await this.AssertPagesAsync(owner, Query() with { MissingOnly = true }, $"id <> '{complete}'").ConfigureAwait(true);

        // Unaccented search over name, code, position and department; LIKE characters are text.
        foreach (string search in new[] { "nguyen thi dang", "ĐẶNG", "ke toan", "phong a" })
        {
            Assert.Contains((await this.People().ListPeopleAsync(owner, Query(search)).ConfigureAwait(true)).Rows, r => r.RecordId == complete);
        }

        Assert.Empty((await this.People().ListPeopleAsync(owner, Query("%")).ConfigureAwait(true)).Rows);
    }

    private static int Day(int fromToday)
        => StaffRecordPolicy.ToWireDate(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(fromToday));

    private static PeopleQuery Query(string search = "")
        => new(search, StaffEmploymentFilter.All, false, 0, false, PeopleSignInFilter.All, Guid.Empty, Guid.Empty, string.Empty, Guid.Empty, Guid.Empty);

    private static SaveStaffPersonalCommand Personal(string name, string phone = "000")
        => new(name, MemberGender.Female, 19900101, "Việt Nam", "Đà Nẵng", phone, "E", "Mẹ", "000", string.Empty);

    private static SaveStaffPapersCommand Papers(StaffValueAction action, string number = IdNumber, string place = "Hà Nội")
        => new(StaffPaperKind.IdCard, action, action == StaffValueAction.Set ? number : string.Empty, 20200101, place, 0);

    private static SaveStaffWorkCommand Work(string code, int start = 20240101, Guid manager = default)
        => new(code, "Kế toán", "Phòng A", start, "Cử nhân", string.Empty, manager);

    private static SaveStaffLeavingCommand Leaving(int date) => new(date, string.Empty);

    private static SaveStaffContractCommand Contract(Guid row, int signed, int expiry = 0)
        => new(row, Guid.Empty, StaffContractType.Indefinite, "HD1", signed, expiry);

    private static SaveStaffPayCommand Pay(Guid row, int effective, long salary)
        => new(row, effective, StaffValueAction.Set, salary, string.Empty);

    private static RequestContext Caller(Organization organization, string who)
    {
        IReadOnlyList<OrganizationRoleDefinition> system = SystemRoleCatalog.CreateSystemRoles(organization.Id, DateTimeOffset.UnixEpoch);
        List<OrganizationRoleDefinition> held = [];
        foreach (string part in who.Split('+'))
        {
            if (part.StartsWith("hr:", StringComparison.Ordinal))
            {
                held.Add(new OrganizationRoleDefinition
                {
                    Id = RoleId.NewVersion7(),
                    OrganizationId = organization.Id,
                    Slug = "hr",
                    DisplayName = "HR",
                    Priority = 100,
                    AuthorityTier = Nalix.Abstractions.Security.PermissionLevel.USER,
                    Permissions = [.. part[3..].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(static n => "staff.record." + n)],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                });
            }
            else
            {
                held.Add(system.Single(r => r.Slug.Equals(part, StringComparison.OrdinalIgnoreCase)));
            }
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

    private readonly List<ChaChaStaffValueProtector> _protectors = [];

    private StaffRecordService Service(int? key = 1)
        => new(new PostgresStaffRecordStore(_runtime), this.Protector(key), new MemberProvisioning(new PostgresMemberDirectory(_runtime), new PostgresOrganizationRoleStore(_runtime), new PostgresOrganizationStore(_runtime), TimeProvider.System), TimeProvider.System, _log);

    private PeopleService People(int? key = 1)
        => new(new PostgresPeopleStore(_runtime), this.Protector(key), TimeProvider.System, NullLogger<PeopleService>.Instance);

    private ChaChaStaffValueProtector? Protector(int? key)
    {
        ChaChaStaffValueProtector? protector = null;
        if (key is { } seed)
        {
            byte[] master = new byte[32];
            Array.Fill(master, (byte)seed);
            Assert.True(ChaChaStaffValueProtector.TryCreate(Convert.ToBase64String(master), out protector));
            _protectors.Add(protector!);
        }

        return protector;
    }

    private async Task<Guid> CreateAsync(Organization organization, StaffRecordService service)
    {
        Guid record = Guid.CreateVersion7();
        Assert.Equal(OpStatus.Ok, await service.CreateAsync(Caller(organization, "owner"), record, PersonName, string.Empty).ConfigureAwait(false));
        return record;
    }

    // A record that lacks nothing, with every protected value.
    private async Task<Guid> FillAsync(Organization organization, StaffRecordService service)
    {
        RequestContext owner = Caller(organization, "owner");
        Guid record = await this.CreateAsync(organization, service).ConfigureAwait(false);
        await this.WriteAsync(owner, service, record, Personal(PersonName)).ConfigureAwait(false);
        await this.WriteAsync(owner, service, record, Papers(StaffValueAction.Set)).ConfigureAwait(false);
        await this.WriteAsync(owner, service, record, Work(string.Empty)).ConfigureAwait(false);
        await this.WriteAsync(owner, service, record, new SaveStaffPayInsuranceCommand(
            StaffSocialInsurance.No, 0, StaffValueAction.Set, TaxCode, "Bank", StaffValueAction.Set, Account)).ConfigureAwait(false);
        await this.WriteAsync(owner, service, record, Contract(Guid.CreateVersion7(), 20240101)).ConfigureAwait(false);
        await this.WriteAsync(owner, service, record, Pay(Guid.CreateVersion7(), 20240101, Salary)).ConfigureAwait(false);
        return record;
    }

    private async Task WriteAsync(RequestContext context, StaffRecordService service, Guid record, StaffWriteCommand command)
        => Assert.Equal(OpStatus.Ok, await service.WriteAsync(context, record, await this.VersionAsync(record).ConfigureAwait(false), command).ConfigureAwait(false));

    private Task<long> VersionAsync(Guid record)
        => this.ScalarAsync<long>($"SELECT max(version) FROM staff_record WHERE id = '{record}'");

    private Task<long> AuditCountAsync(AuditAction action)
        => this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE action = {(int)action}");

    private async Task<PeopleRow> RowAsync(RequestContext context, Guid record)
        => (await this.AllAsync(context, Query()).ConfigureAwait(false)).Single(r => r.RecordId == record);

    // Every record of every page; the accounts without one are listed too and are not records.
    private async Task<List<PeopleRow>> AllAsync(RequestContext context, PeopleQuery query)
    {
        List<PeopleRow> rows = [];
        while (true)
        {
            PeopleOutcome page = await this.People().ListPeopleAsync(context, query).ConfigureAwait(false);
            Assert.Equal(OpStatus.Ok, page.Status);
            rows.AddRange(page.Rows);
            if (!page.HasMore)
            {
                return [.. rows.Where(static r => r.RecordId != Guid.Empty)];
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

    private async Task AssertPagesAsync(RequestContext context, PeopleQuery query, string where)
    {
        List<PeopleRow> rows = await this.AllAsync(context, query).ConfigureAwait(false);
        long expected = await this.ScalarAsync<long>($"SELECT count(*) FROM staff_record r WHERE {where}").ConfigureAwait(false);
        Assert.NotEqual(0, expected);
        Assert.Equal(expected, rows.Count);
        Assert.Equal(expected, rows.Select(static r => r.RecordId).Distinct().Count());
    }

    private Task BulkAsync(Organization organization, int count)
        => this.ExecAsync(
            $"""
            INSERT INTO staff_record (organization_id, id, name, leaving_date, created_at, updated_at)
            SELECT '{organization.Id.Value}', gen_random_uuid(), 'Person ' || (g % 40),
                   CASE WHEN g % 3 = 0 THEN current_date - 800 END, now(), now()
            FROM generate_series(1, {count}) g;
            INSERT INTO staff_contract (organization_id, record_id, id, contract_type, number, signing_date, expiry)
            SELECT r.organization_id, r.id, gen_random_uuid(), 2, 'C', current_date - 100, current_date + 10
            FROM (SELECT organization_id, id, row_number() OVER (ORDER BY id) AS n FROM staff_record WHERE name LIKE 'Person %') r
            WHERE r.n % 4 = 0;
            INSERT INTO staff_pay (organization_id, record_id, id, effective_date, pay_grade)
            SELECT organization_id, id, gen_random_uuid(), current_date - 100, 'A' FROM staff_record WHERE name LIKE 'Person %';
            """);

    private async Task<Organization> SeedOrganizationAsync()
    {
        OrganizationId id = OrganizationId.NewVersion7();
        Organization organization = new(id, Guid.CreateVersion7(), Guid.CreateVersion7());
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES ('{id.Value}', 'o-{id.Value:N}', 'Organization', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{id.Value}', '{organization.Actor}', 'Actor', 1, 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{id.Value}', '{organization.Member}', 'Member', 1, 1);
            """).ConfigureAwait(false);
        return organization;
    }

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

    private sealed record Organization(OrganizationId Id, Guid Actor, Guid Member);

    private sealed class ListLogger : ILogger<StaffRecordService>
    {
        private readonly StringBuilder _text = new();

        public string Text => _text.ToString();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_text)
            {
                _ = _text.AppendLine(formatter(state, exception)).Append(exception);
            }
        }
    }
}
