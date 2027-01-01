// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Customers;
using Nx.Infrastructure.Persistence.Omnichannel.Customers;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Customers;

// Import and export of the list on PostgreSQL.
public sealed partial class CustomerBookStoreIntegrationTests
{
    [Fact]
    public async Task ALineSentTwice_IsOneCustomer_AndAudited_Once()
    {
        Tenant tenant = await this.SeedTenantAsync("twice").ConfigureAwait(true);
        NewCustomer[] lines = [New(tenant, "0901000001"), New(tenant, string.Empty)];

        Assert.Equal([CustomerImportOutcome.Added, CustomerImportOutcome.Added], await this.ImportAsync(tenant, lines).ConfigureAwait(true));
        // Sent again with another name: the line is the same, and the customer it wrote is left as it is.
        Assert.Equal(
            [CustomerImportOutcome.Added, CustomerImportOutcome.Added],
            await this.ImportAsync(tenant, [.. lines.Select(static l => l with { DisplayName = "Đổi" })]).ConfigureAwait(true));

        Assert.Equal("Khách mới,Khách mới", await this.ScalarAsync($"SELECT string_agg(display_name, ',') FROM omni_contact WHERE organization_id = '{tenant.Id.Value}'").ConfigureAwait(true));
        Assert.Equal("2", await this.ScalarAsync($"SELECT string_agg(detail_json->>'count', ',') FROM audit_log WHERE organization_id = '{tenant.Id.Value}' AND action = {(int)AuditAction.CustomersImported}").ConfigureAwait(true));
    }

    [Fact]
    public async Task ANumberInUse_IsNotWritten_AndExistingCustomersStayAsTheyAre()
    {
        Tenant tenant = await this.SeedTenantAsync("in-use").ConfigureAwait(true);
        Guid holder = await this.SeedContactAsync(tenant, "Đã có", "0901000002", s_now).ConfigureAwait(true);
        NewCustomer first = New(tenant, "0901000003");

        CustomerImportOutcome[] outcomes = await this.ImportAsync(tenant, [New(tenant, "0901000002"), first, New(tenant, "0901000003")]).ConfigureAwait(true);

        Assert.Equal([CustomerImportOutcome.NumberInUse, CustomerImportOutcome.Added, CustomerImportOutcome.NumberInUse], outcomes);
        Assert.Equal("Khách mới,Đã có", await this.ScalarAsync($"SELECT string_agg(display_name, ',' ORDER BY display_name COLLATE \"C\") FROM omni_contact WHERE organization_id = '{tenant.Id.Value}'").ConfigureAwait(true));
        Assert.Equal("0901000002", await this.ScalarAsync($"SELECT phone FROM omni_contact WHERE id = '{holder}'").ConfigureAwait(true));
        Assert.Equal("0901000003", await this.ScalarAsync($"SELECT phone FROM omni_contact WHERE id = '{first.ContactId}'").ConfigureAwait(true));
    }

    [Fact]
    public async Task AnErasedOrMergedCustomer_FreesTheNumber_AndTheirLineIsNotWrittenAgain()
    {
        Tenant tenant = await this.SeedTenantAsync("gone").ConfigureAwait(true);
        NewCustomer erased = New(tenant, "0901000004");
        NewCustomer merged = New(tenant, "0901000005");
        _ = await this.ImportAsync(tenant, [erased, merged]).ConfigureAwait(true);
        Guid survivor = await this.SeedContactAsync(tenant, "Giữ", null, s_now).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET display_name = '', phone = NULL, erased_at = now() WHERE id = '{erased.ContactId}'").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET merged_into_id = '{survivor}' WHERE id = '{merged.ContactId}'").ConfigureAwait(true);

        CustomerImportOutcome[] resent = await this.ImportAsync(tenant, [erased, merged]).ConfigureAwait(true);
        CustomerImportOutcome[] again = await this.ImportAsync(tenant, [New(tenant, "0901000004"), New(tenant, "0901000005")]).ConfigureAwait(true);

        Assert.Equal([CustomerImportOutcome.Added, CustomerImportOutcome.Added], resent);
        Assert.Equal([CustomerImportOutcome.Added, CustomerImportOutcome.Added], again);
        Assert.Equal(string.Empty, await this.ScalarAsync($"SELECT display_name FROM omni_contact WHERE id = '{erased.ContactId}'").ConfigureAwait(true));
    }

    [Fact]
    public async Task AnIdAnotherContactHas_IsInvalid_AndTheSameIdOrNumberElsewhereIsNoObstacle()
    {
        Tenant mine = await this.SeedTenantAsync("import-mine").ConfigureAwait(true);
        Tenant theirs = await this.SeedTenantAsync("import-theirs").ConfigureAwait(true);
        Guid colleagues = await this.SeedContactAsync(mine, "Của đồng nghiệp", null, s_now, createdBy: await this.SeedMemberAsync(mine).ConfigureAwait(true)).ConfigureAwait(true);
        Guid written = await this.SeedContactAsync(mine, "Từ kênh", null, s_now).ConfigureAwait(true);
        Guid foreign = await this.SeedContactAsync(theirs, "Bên kia", "0901000006", s_now).ConfigureAwait(true);

        // As the superuser, which row-level security does not bind: each statement must filter by itself.
        CustomerImportOutcome[] outcomes = [.. await new PostgresCustomerBookStore(_admin!)
            .ImportAsync(
                mine.Id,
                [New(mine, string.Empty) with { ContactId = colleagues }, New(mine, string.Empty) with { ContactId = written }, New(mine, "0901000006") with { ContactId = foreign }],
                added => Audit(mine, added))
            .ConfigureAwait(true)];

        Assert.Equal([CustomerImportOutcome.Invalid, CustomerImportOutcome.Invalid, CustomerImportOutcome.Added], outcomes);
        Assert.Equal("Bên kia", await this.ScalarAsync($"SELECT display_name FROM omni_contact WHERE organization_id = '{theirs.Id.Value}' AND id = '{foreign}'").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync($"SELECT count(*) FROM omni_contact WHERE organization_id = '{theirs.Id.Value}'").ConfigureAwait(true));
    }

    [Fact]
    public async Task TwoFilesWithTheSameNumbers_AtOnce_WriteEachOnce()
    {
        Tenant tenant = await this.SeedTenantAsync("race").ConfigureAwait(true);
        NewCustomer[] lines = [.. Enumerable.Range(0, 50).Select(i => New(tenant, $"09020000{i:D2}"))];
        NewCustomer[] others = [.. lines.Reverse().Select(static l => l with { ContactId = Guid.CreateVersion7() })];

        CustomerImportOutcome[][] outcomes = await Task.WhenAll(
            this.ImportAsync(tenant, lines),
            this.ImportAsync(tenant, others),
            this.ImportAsync(tenant, lines)).ConfigureAwait(true);

        Assert.Equal(50L, await this.ScalarAsync($"SELECT count(*) FROM omni_contact WHERE organization_id = '{tenant.Id.Value}'").ConfigureAwait(true));
        Assert.Equal(50L, await this.ScalarAsync($"SELECT sum((detail_json->>'count')::int) FROM audit_log WHERE organization_id = '{tenant.Id.Value}' AND action = {(int)AuditAction.CustomersImported}").ConfigureAwait(true));
        // Each number is written by one of the two files, and the line sent twice says the same both times.
        Assert.Equal(outcomes[0], outcomes[2]);
        Assert.All(Enumerable.Range(0, 50), i => Assert.NotEqual(outcomes[0][i], outcomes[1][49 - i]));
    }

    [Fact]
    public async Task AnImportedCustomer_HoldsWhatTheLineSays()
    {
        Tenant tenant = await this.SeedTenantAsync("fields").ConfigureAwait(true);
        NewCustomer line = New(tenant, "0901000007", new CustomerDetails(0, 3, 4, 2000, "a@b.vn", MemberGender.Female));

        _ = await this.ImportAsync(tenant, [line]).ConfigureAwait(true);

        Assert.Equal(
            $"0901000007|3|4|2000|a@b.vn|{(int)MemberGender.Female}|{tenant.Member}",
            await this.ScalarAsync($"SELECT phone || '|' || birth_day || '|' || birth_month || '|' || birth_year || '|' || email || '|' || gender || '|' || created_by_member_id FROM omni_contact WHERE id = '{line.ContactId}'").ConfigureAwait(true));
    }

    [Fact]
    public async Task FullNumbers_AreReadInsideTheOrganizationOnly_AndNotOfTheErased()
    {
        Tenant mine = await this.SeedTenantAsync("phones-mine").ConfigureAwait(true);
        Tenant theirs = await this.SeedTenantAsync("phones-theirs").ConfigureAwait(true);
        Guid with = await this.SeedContactAsync(mine, "A", "0901000008", s_now).ConfigureAwait(true);
        Guid without = await this.SeedContactAsync(mine, "B", null, s_now).ConfigureAwait(true);
        Guid erased = await this.SeedContactAsync(mine, "C", "0901000009", s_now).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET erased_at = now() WHERE id = '{erased}'").ConfigureAwait(true);
        Guid foreign = await this.SeedContactAsync(theirs, "D", "0901000010", s_now).ConfigureAwait(true);

        foreach (PostgresCustomerBookStore store in new[] { new PostgresCustomerBookStore(_admin!), _store! })
        {
            IReadOnlyDictionary<Guid, string> phones = await store.ReadPhonesAsync(mine.Id, [with, without, erased, foreign]).ConfigureAwait(true);

            Assert.Equal([KeyValuePair.Create(with, "0901000008")], phones);
        }
    }

    [Fact]
    public async Task ACountStopsAtTheCapAsked()
    {
        Tenant tenant = await this.SeedTenantAsync("cap").ConfigureAwait(true);
        for (int i = 0; i < 3; i++)
        {
            _ = await this.SeedContactAsync(tenant, "K", null, s_now).ConfigureAwait(true);
        }

        Assert.Equal(new CustomerBookCount(2, true), await _store!.CountAsync(tenant.Id, Assigner(tenant), new CustomerBookQuery(), 2).ConfigureAwait(true));
        Assert.Equal(new CustomerBookCount(3, false), await _store.CountAsync(tenant.Id, Assigner(tenant), new CustomerBookQuery(), 3).ConfigureAwait(true));
    }

    private static AuditLogEntry Audit(Tenant tenant, int added)
        => AuditLogEntry.Create(tenant.Id, new MemberId(tenant.Member), AuditAction.CustomersImported, s_now, detailJson: $$"""{"count":{{added}}}""");

    private async Task<CustomerImportOutcome[]> ImportAsync(Tenant tenant, IReadOnlyList<NewCustomer> customers)
        => [.. await _store!.ImportAsync(tenant.Id, customers, added => Audit(tenant, added)).ConfigureAwait(false)];
}
