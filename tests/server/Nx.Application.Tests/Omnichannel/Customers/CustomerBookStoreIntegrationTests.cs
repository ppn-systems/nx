// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Customers;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Omnichannel.Customers;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Customers;

/// <summary>
/// The book of all customers on PostgreSQL: the filters, the orders and their pages, who sees whom, adding by hand, the
/// details, and what merge, erasure and export do with them. The store runs as <c>nx_runtime</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed partial class CustomerBookStoreIntegrationTests : IAsyncLifetime
{
    private const int All = 1;
    private const int AssignedAndUnassigned = 2;
    private const int AssignedOnly = 3;
    private const int Open = 0;
    private const int Won = 1;
    private const int Lost = 2;

    private static readonly DateTimeOffset s_now = new(2026, 12, 29, 8, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private PostgresCustomerBookStore? _store;
    private int _threads;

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

        NpgsqlConnectionStringBuilder runtime = new(adminConnStr) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtime = PostgresDataSourceFactory.Create(runtime.ConnectionString);
        _store = new PostgresCustomerBookStore(_runtime);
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
    public async Task EachFilter_Alone_AndThreeTogether_ReadWhatTheyName()
    {
        Tenant tenant = await this.SeedTenantAsync("filters").ConfigureAwait(true);
        Guid agent = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid second = await this.SeedAccountAsync(tenant, All, ChannelKind.FacebookPage).ConfigureAwait(true);
        Guid stage = await this.SeedStageAsync(tenant, "Báo giá").ConfigureAwait(true);
        Guid red = await this.SeedTagAsync(tenant, "đỏ").ConfigureAwait(true);
        Guid blue = await this.SeedTagAsync(tenant, "xanh").ConfigureAwait(true);

        Guid an = await this.SeedContactAsync(tenant, "Nguyễn Văn Ân", "0901234567", s_now.AddDays(-9)).ConfigureAwait(true);
        Guid anTalk = await this.SeedConversationAsync(tenant, an, tenant.Account, [agent]).ConfigureAwait(true);
        await this.TagAsync(tenant, anTalk, red).ConfigureAwait(true);
        await this.SeedDealAsync(tenant, an, Open, stage: stage).ConfigureAwait(true);
        await this.SeedDealAsync(tenant, an, Won, closed: s_now.AddDays(-3)).ConfigureAwait(true);

        Guid binh = await this.SeedContactAsync(tenant, "Trần Bình 100%", null, s_now.AddDays(-5)).ConfigureAwait(true);
        Guid binhTalk = await this.SeedConversationAsync(tenant, binh, second, []).ConfigureAwait(true);
        await this.TagAsync(tenant, binhTalk, blue).ConfigureAwait(true);
        await this.SeedDealAsync(tenant, binh, Open).ConfigureAwait(true);
        await this.SeedDealAsync(tenant, binh, Lost, closed: s_now.AddDays(-2)).ConfigureAwait(true);

        Guid chi = await this.SeedContactAsync(tenant, "Lê Chi_1", "0912000888", s_now.AddDays(-1)).ConfigureAwait(true);
        _ = await this.SeedConversationAsync(tenant, chi, tenant.Account, [tenant.Member]).ConfigureAwait(true);

        async Task ExpectAsync(CustomerBookQuery query, params Guid[] expected)
        {
            CustomerBookScope scope = Assigner(tenant);
            CustomerBookPage page = await _store!.ListAsync(tenant.Id, scope, query, null, 50).ConfigureAwait(false);
            Assert.Equal(expected.Order(), page.Customers.Select(static c => c.ContactId).Order());
            Assert.Equal(new CustomerBookCount(expected.Length, false), await _store.CountAsync(tenant.Id, scope, query, CustomerBookRules.CountCap).ConfigureAwait(false));
        }

        await ExpectAsync(new CustomerBookQuery(), an, binh, chi).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { Text = "nguyen van an" }, an).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { Text = "BÌNH" }, binh).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { Text = "%" }, binh).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { Text = "_" }, chi).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { Text = "\\" }).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { Text = "4567" }, an).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { Text = "+84 901 234" }, an).ConfigureAwait(true);
        // Three digits are not enough for a phone; as text they are part of no name here.
        await ExpectAsync(new CustomerBookQuery { Text = "888" }).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { StageId = stage }, an).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { StageId = tenant.Stage }, binh).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { TagIds = [red] }, an).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { TagIds = [red, blue] }, an, binh).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { AssigneeMemberId = agent }, an).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { Unassigned = true }, binh).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { Phone = InboxPhoneFilter.WithPhone }, an, chi).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { Phone = InboxPhoneFilter.WithoutPhone }, binh).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { ChannelAccountIds = [second] }, binh).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { ChannelAccountIds = [second, tenant.Account] }, an, binh, chi).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { Bought = CustomerBoughtFilter.Bought }, an).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { Bought = CustomerBoughtFilter.NotBought }, binh, chi).ConfigureAwait(true);
        // From counts the instant itself, to does not.
        await ExpectAsync(new CustomerBookQuery { AddedFrom = s_now.AddDays(-5) }, binh, chi).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { AddedTo = s_now.AddDays(-5) }, an).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { Phone = InboxPhoneFilter.WithPhone, Bought = CustomerBoughtFilter.NotBought, ChannelAccountIds = [tenant.Account] }, chi).ConfigureAwait(true);
        await ExpectAsync(new CustomerBookQuery { TagIds = [red, blue], StageId = tenant.Stage, Unassigned = true }, binh).ConfigureAwait(true);

        // Every order reads through the same filters.
        foreach (CustomerBookOrder order in Enum.GetValues<CustomerBookOrder>())
        {
            foreach (bool ascending in order == CustomerBookOrder.LastMessage ? [false] : new[] { false, true })
            {
                CustomerBookQuery query = new() { Order = order, Ascending = ascending, Phone = InboxPhoneFilter.WithPhone, Text = "l" };
                Assert.Equal([chi], (await _store!.ListAsync(tenant.Id, Assigner(tenant), query, null, 50).ConfigureAwait(true)).Customers.Select(static c => c.ContactId));
            }
        }
    }

    [Theory]
    [InlineData(CustomerBookOrder.LastMessage, false)]
    [InlineData(CustomerBookOrder.Name, false)]
    [InlineData(CustomerBookOrder.Name, true)]
    [InlineData(CustomerBookOrder.TimesBought, false)]
    [InlineData(CustomerBookOrder.TimesBought, true)]
    [InlineData(CustomerBookOrder.LastPurchase, false)]
    [InlineData(CustomerBookOrder.LastPurchase, true)]
    [InlineData(CustomerBookOrder.Added, false)]
    [InlineData(CustomerBookOrder.Added, true)]
    public async Task EachOrder_PagesThroughTiesAndMissingValues_WithMissingLast(CustomerBookOrder order, bool ascending)
    {
        Tenant tenant = await this.SeedTenantAsync("orders").ConfigureAwait(true);
        // Name, times bought, last purchase, added, last message. Ties in every column; "Án", "an" and "AN" are one name.
        (string Name, int Times, int? Bought, int Added, int? Message)[] rows =
        [
            ("Án", 2, -10, -50, -1),
            ("an", 1, -10, -50, -1),
            ("AN", 2, -20, -40, -2),
            ("Bình", 1, -20, -30, null),
            ("", 0, null, -30, -3),
            ("", 0, null, -20, null),
            ("Chi", 0, null, -60, -3),
            ("Dũng", 3, -5, -10, null),
        ];
        List<Seeded> seeded = [];
        foreach ((string name, int times, int? bought, int added, int? message) in rows)
        {
            Guid contact = await this.SeedContactAsync(tenant, name, null, s_now.AddMinutes(added)).ConfigureAwait(true);
            for (int i = 0; i < times; i++)
            {
                await this.SeedDealAsync(tenant, contact, Won, closed: s_now.AddDays(bought!.Value - i)).ConfigureAwait(true);
            }

            // A lost deal is no purchase, however late it was closed.
            await this.SeedDealAsync(tenant, contact, Lost, closed: s_now.AddDays(added)).ConfigureAwait(true);

            if (message is { } minutes)
            {
                _ = await this.SeedConversationAsync(tenant, contact, tenant.Account, [], s_now.AddMinutes(minutes)).ConfigureAwait(true);
            }

            seeded.Add(new Seeded(contact, name, times, times == 0 ? null : bought, added, message));
        }

        Dictionary<CustomerBookOrder, Guid[]> byOrder = new()
        {
            [CustomerBookOrder.LastMessage] = Sorted(seeded, static s => s.Message, ascending: false),
            [CustomerBookOrder.Name] = Sorted(seeded, static s => Folded(s.Name), ascending),
            [CustomerBookOrder.TimesBought] = Sorted(seeded, static s => (int?)s.Times, ascending),
            [CustomerBookOrder.LastPurchase] = Sorted(seeded, static s => s.Bought, ascending),
            [CustomerBookOrder.Added] = Sorted(seeded, static s => (int?)s.Added, ascending),
        };
        Guid[] expected = byOrder[order];

        CustomerBookQuery query = new() { Order = order, Ascending = ascending };
        foreach (int size in new[] { 1, 2, 3, 50 })
        {
            Assert.Equal(expected, await this.PageAllAsync(tenant, Assigner(tenant), query, size).ConfigureAwait(true));
        }

        CustomerBookPage exact = await _store!.ListAsync(tenant.Id, Assigner(tenant), query, null, expected.Length).ConfigureAwait(true);
        CustomerBookPage oneShort = await _store.ListAsync(tenant.Id, Assigner(tenant), query, null, expected.Length - 1).ConfigureAwait(true);
        Assert.Equal((false, expected.Length), (exact.HasMore, exact.Customers.Count));
        Assert.Equal((true, expected.Length - 1), (oneShort.HasMore, oneShort.Customers.Count));
    }

    [Fact]
    public async Task ARow_CarriesWhatTheBookShows_WithThePhoneMasked()
    {
        Tenant tenant = await this.SeedTenantAsync("row").ConfigureAwait(true);
        Guid red = await this.SeedTagAsync(tenant, "đỏ").ConfigureAwait(true);
        Guid second = await this.SeedAccountAsync(tenant, All, ChannelKind.FacebookPage).ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(tenant, "Khách", "0901234567", s_now.AddDays(-9)).ConfigureAwait(true);
        Guid older = await this.SeedConversationAsync(tenant, contact, tenant.Account, [tenant.Member], s_now.AddDays(-2)).ConfigureAwait(true);
        Guid newer = await this.SeedConversationAsync(tenant, contact, second, [tenant.Member], s_now.AddDays(-1)).ConfigureAwait(true);
        await this.TagAsync(tenant, older, red).ConfigureAwait(true);
        await this.TagAsync(tenant, newer, red).ConfigureAwait(true);
        Guid earlier = await this.SeedStageAsync(tenant, "Cũ").ConfigureAwait(true);
        await this.SeedDealAsync(tenant, contact, Lost, stage: earlier, closed: s_now.AddDays(-30)).ConfigureAwait(true);
        await this.SeedDealAsync(tenant, contact, Open).ConfigureAwait(true);
        await this.SeedDealAsync(tenant, contact, Won, closed: s_now.AddDays(-8)).ConfigureAwait(true);
        await this.SeedDealAsync(tenant, contact, Won, closed: s_now.AddDays(-4)).ConfigureAwait(true);
        await this.SeedDealAsync(tenant, contact, Lost, closed: s_now.AddDays(-1)).ConfigureAwait(true);

        CustomerBookPage page = await _store!.ListAsync(tenant.Id, Assigner(tenant), new CustomerBookQuery(), null, 10).ConfigureAwait(true);

        CustomerBookRow row = Assert.Single(page.Customers);
        Assert.Equal((contact, "Khách", "•••567", tenant.Stage, 2), (row.ContactId, row.DisplayName, row.MaskedPhone, row.StageId, row.TimesBought));
        Assert.Equal([ChannelKind.ZaloPersonal, ChannelKind.FacebookPage], row.ChannelKinds);
        Assert.Equal([red], row.TagIds);
        Assert.Equal([tenant.Member], row.AssigneeMemberIds);
        Assert.Equal((s_now.AddDays(-4), s_now.AddDays(-1), s_now.AddDays(-9), newer), (row.LastPurchaseAt!.Value, row.LastMessageAt!.Value, row.AddedAt, row.ConversationId));

        // The time of the last message follows the conversations: forward with a new message, never back.
        await this.ExecAsync($"UPDATE omni_conversation SET last_message_at = '{Sql(s_now)}' WHERE id = '{older}'").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET last_message_at = '{Sql(s_now.AddDays(-30))}' WHERE id = '{newer}'").ConfigureAwait(true);
        row = Assert.Single((await _store.ListAsync(tenant.Id, Assigner(tenant), new CustomerBookQuery(), null, 10).ConfigureAwait(true)).Customers);
        Assert.Equal((s_now, older), (row.LastMessageAt!.Value, row.ConversationId));

        // A closed deal is in no step.
        await this.ExecAsync($"DELETE FROM omni_deal WHERE contact_id = '{contact}' AND outcome = {Open}").ConfigureAwait(true);
        row = Assert.Single((await _store.ListAsync(tenant.Id, Assigner(tenant), new CustomerBookQuery(), null, 10).ConfigureAwait(true)).Customers);
        Assert.Equal(Guid.Empty, row.StageId);
    }

    [Fact]
    public async Task GroupsMergedAndErasedContacts_AreNotInTheBook_AndNoCountTellsOfThem()
    {
        Tenant tenant = await this.SeedTenantAsync("absent").ConfigureAwait(true);
        Guid kept = await this.SeedContactAsync(tenant, "Còn", null, s_now).ConfigureAwait(true);
        Guid group = await this.SeedContactAsync(tenant, "Nhóm", null, s_now).ConfigureAwait(true);
        Guid talk = await this.SeedConversationAsync(tenant, group, tenant.Account, []).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET kind = 1 WHERE id = '{talk}'").ConfigureAwait(true);
        Guid merged = await this.SeedContactAsync(tenant, "Gộp", null, s_now).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET merged_into_id = '{kept}' WHERE id = '{merged}'").ConfigureAwait(true);
        Guid erased = await this.SeedContactAsync(tenant, "Xoá", null, s_now).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET erased_at = now() WHERE id = '{erased}'").ConfigureAwait(true);

        foreach (CustomerBookOrder order in Enum.GetValues<CustomerBookOrder>())
        {
            Assert.Equal([kept], await this.PageAllAsync(tenant, Assigner(tenant), new CustomerBookQuery { Order = order }, 1).ConfigureAwait(true));
        }

        Assert.Equal(1, (await _store!.CountAsync(tenant.Id, Assigner(tenant), new CustomerBookQuery(), CustomerBookRules.CountCap).ConfigureAwait(true)).Total);
    }

    [Fact]
    public async Task WithoutAssign_AMemberSeesWhatTheirConversationsAllow_AndWhatTheyAddedThemselves()
    {
        Tenant tenant = await this.SeedTenantAsync("visible").ConfigureAwait(true);
        Guid agent = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid colleague = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid open = await this.SeedAccountAsync(tenant, All, ChannelKind.FacebookPage).ConfigureAwait(true);
        Guid shared = await this.SeedAccountAsync(tenant, AssignedAndUnassigned, ChannelKind.ZaloPersonal).ConfigureAwait(true);
        Guid red = await this.SeedTagAsync(tenant, "đỏ").ConfigureAwait(true);

        async Task<Guid> CustomerAsync(Guid account, params Guid[] assignees)
        {
            Guid contact = await this.SeedContactAsync(tenant, "Khách", null, s_now).ConfigureAwait(false);
            _ = await this.SeedConversationAsync(tenant, contact, account, assignees).ConfigureAwait(false);
            return contact;
        }

        Guid inOpen = await CustomerAsync(open, colleague).ConfigureAwait(true);
        Guid inSharedFree = await CustomerAsync(shared).ConfigureAwait(true);
        Guid inSharedTheirs = await CustomerAsync(shared, agent).ConfigureAwait(true);
        _ = await CustomerAsync(shared, colleague).ConfigureAwait(true);
        _ = await CustomerAsync(tenant.Account).ConfigureAwait(true);
        Guid assigned = await CustomerAsync(tenant.Account, agent).ConfigureAwait(true);
        Guid own = await this.SeedContactAsync(tenant, "Tự thêm", null, s_now, createdBy: agent).ConfigureAwait(true);
        _ = await this.SeedContactAsync(tenant, "Của đồng nghiệp", null, s_now, createdBy: colleague).ConfigureAwait(true);
        _ = await this.SeedContactAsync(tenant, "Không ai thêm", null, s_now).ConfigureAwait(true);
        // Added by the agent, but it has a conversation they do not see: the conversation decides.
        Guid lost = await this.SeedContactAsync(tenant, "Đã nhắn", null, s_now, createdBy: agent).ConfigureAwait(true);
        _ = await this.SeedConversationAsync(tenant, lost, tenant.Account, [colleague]).ConfigureAwait(true);

        // A second, hidden conversation of a customer the agent sees tells them nothing.
        Guid hidden = await this.SeedConversationAsync(tenant, inOpen, tenant.Account, [colleague], s_now.AddHours(5)).ConfigureAwait(true);
        await this.TagAsync(tenant, hidden, red).ConfigureAwait(true);

        CustomerBookScope asAgent = new(agent, SeesEveryContact: false);
        Guid[] seen = [inOpen, inSharedFree, inSharedTheirs, assigned, own];
        foreach (CustomerBookOrder order in Enum.GetValues<CustomerBookOrder>())
        {
            Assert.Equal(seen.Order(), (await this.PageAllAsync(tenant, asAgent, new CustomerBookQuery { Order = order }, 2).ConfigureAwait(true)).Order());
        }

        Assert.Equal(seen.Length, (await _store!.CountAsync(tenant.Id, asAgent, new CustomerBookQuery(), CustomerBookRules.CountCap).ConfigureAwait(true)).Total);
        CustomerBookRow row = (await _store.ListAsync(tenant.Id, asAgent, new CustomerBookQuery(), null, 50).ConfigureAwait(true)).Customers.Single(c => c.ContactId == inOpen);
        Assert.Equal([ChannelKind.FacebookPage], row.ChannelKinds);
        Assert.Equal([colleague], row.AssigneeMemberIds);
        Assert.Empty(row.TagIds);
        Assert.NotEqual(hidden, row.ConversationId);
        Assert.Empty(await this.PageAllAsync(tenant, asAgent, new CustomerBookQuery { TagIds = [red] }, 50).ConfigureAwait(true));
        Assert.Empty(await this.PageAllAsync(tenant, asAgent, new CustomerBookQuery { ChannelAccountIds = [tenant.Account], Unassigned = true }, 50).ConfigureAwait(true));
        Assert.Equal([assigned], await this.PageAllAsync(tenant, asAgent, new CustomerBookQuery { ChannelAccountIds = [tenant.Account] }, 50).ConfigureAwait(true));
        // What they see as free: the shared one, and their own without conversation.
        Assert.Equal(new[] { inSharedFree, own }.Order(), (await this.PageAllAsync(tenant, asAgent, new CustomerBookQuery { Unassigned = true }, 50).ConfigureAwait(true)).Order());
        // Who is in charge is asked of the conversations they see: the colleague's hidden ones are not among them.
        Assert.Equal([inOpen], await this.PageAllAsync(tenant, asAgent, new CustomerBookQuery { AssigneeMemberId = colleague }, 50).ConfigureAwait(true));

        Assert.Equal(10, (await _store.CountAsync(tenant.Id, Assigner(tenant), new CustomerBookQuery(), CustomerBookRules.CountCap).ConfigureAwait(true)).Total);
    }

    [Fact]
    public async Task EveryStatement_StaysInsideItsOrganization()
    {
        Tenant mine = await this.SeedTenantAsync("mine").ConfigureAwait(true);
        Tenant theirs = await this.SeedTenantAsync("theirs").ConfigureAwait(true);
        Guid ours = await this.SeedContactAsync(mine, "Khách", "0901234567", s_now).ConfigureAwait(true);
        Guid foreign = await this.SeedContactAsync(theirs, "Khách", "0901234567", s_now).ConfigureAwait(true);
        await this.SeedDealAsync(theirs, foreign, Won, closed: s_now).ConfigureAwait(true);
        _ = await this.SeedConversationAsync(theirs, foreign, theirs.Account, []).ConfigureAwait(true);
        // The same id in the other organization, with a purchase: the key of a contact is organization and id.
        await this.ExecAsync($"INSERT INTO omni_contact (organization_id, id, display_name) VALUES ('{theirs.Id.Value}', '{ours}', 'Trùng')").ConfigureAwait(true);
        await this.SeedDealAsync(theirs, ours, Won, closed: s_now).ConfigureAwait(true);

        // As the superuser, which row-level security does not bind: each statement must filter by itself.
        foreach (PostgresCustomerBookStore store in new[] { new PostgresCustomerBookStore(_admin!), _store! })
        {
            foreach (CustomerBookOrder order in Enum.GetValues<CustomerBookOrder>())
            {
                CustomerBookPage page = await store.ListAsync(mine.Id, Assigner(mine), new CustomerBookQuery { Order = order }, null, 50).ConfigureAwait(true);
                Assert.Equal([ours], page.Customers.Select(static c => c.ContactId));
                Assert.Equal(0, page.Customers[0].TimesBought);
            }

            Assert.Equal(1, (await store.CountAsync(mine.Id, Assigner(mine), new CustomerBookQuery(), CustomerBookRules.CountCap).ConfigureAwait(true)).Total);
            Assert.Null(await store.GetDetailsAsync(mine.Id, foreign).ConfigureAwait(true));
            CustomerDetails changed = new(0, 1, 2, 2000, "a@b.vn", MemberGender.Female);
            Assert.Equal(CustomerDetailsWriteStatus.NotFound, (await store.SetDetailsAsync(mine.Id, foreign, changed, s_now).ConfigureAwait(true)).Status);
        }

        Assert.Equal(new CustomerDetails(0, 0, 0, 0, string.Empty, MemberGender.Unspecified), (await _store!.GetDetailsAsync(theirs.Id, foreign).ConfigureAwait(true))?.Details);

        // The same number in another organization is no obstacle.
        Guid other = await this.SeedContactAsync(theirs, "Khác", "0977000111", s_now).ConfigureAwait(true);
        Assert.Empty(await new PostgresCustomerBookStore(_admin!).CreateAsync(mine.Id, New(mine, "0977000111")).ConfigureAwait(true));
        Assert.NotEqual(Guid.Empty, other);
    }

    [Fact]
    public async Task ACustomerAddedByHand_IsStored_AndItsNumberIsNotUsedTwice()
    {
        Tenant tenant = await this.SeedTenantAsync("create").ConfigureAwait(true);
        NewCustomer first = New(tenant, "0901234567", new CustomerDetails(0, 29, 2, 1996, "An@vn.vn", MemberGender.Male));

        Assert.Empty(await _store!.CreateAsync(tenant.Id, first).ConfigureAwait(true));

        CustomerBookRow row = Assert.Single((await _store.ListAsync(tenant.Id, Assigner(tenant), new CustomerBookQuery(), null, 10).ConfigureAwait(true)).Customers);
        Assert.Equal((first.ContactId, "Khách mới", "•••567", s_now), (row.ContactId, row.DisplayName, row.MaskedPhone, row.AddedAt));
        Assert.Equal((null, Guid.Empty), (row.LastMessageAt, row.ConversationId));
        Assert.Equal(new CustomerDetails(0, 29, 2, 1996, "An@vn.vn", MemberGender.Male), (await _store.GetDetailsAsync(tenant.Id, first.ContactId).ConfigureAwait(true))?.Details);
        Assert.Equal("Khách mới|0901234567|2|" + tenant.Member, await this.ScalarAsync($"SELECT display_name_override || '|' || phone || '|' || phone_source || '|' || created_by_member_id FROM omni_contact WHERE id = '{first.ContactId}'").ConfigureAwait(true));

        NewCustomer again = New(tenant, "0901234567");
        Assert.Equal([first.ContactId], await _store.CreateAsync(tenant.Id, again).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM omni_contact").ConfigureAwait(true));

        // Customers without a number never collide.
        Assert.Empty(await _store.CreateAsync(tenant.Id, New(tenant, string.Empty)).ConfigureAwait(true));
        Assert.Empty(await _store.CreateAsync(tenant.Id, New(tenant, string.Empty)).ConfigureAwait(true));

        // A merged or erased holder is no holder, nor is a group.
        foreach ((string phone, string change) in new[]
        {
            ("0902000001", "merged_into_id = '" + first.ContactId + "'"),
            ("0902000002", "erased_at = now()"),
        })
        {
            Guid gone = await this.SeedContactAsync(tenant, "Cũ", phone, s_now).ConfigureAwait(true);
            await this.ExecAsync($"UPDATE omni_contact SET {change} WHERE id = '{gone}'").ConfigureAwait(true);
            Assert.Empty(await _store.CreateAsync(tenant.Id, New(tenant, phone)).ConfigureAwait(true));
        }

        Guid group = await this.SeedContactAsync(tenant, "Nhóm", "0902000003", s_now).ConfigureAwait(true);
        Guid talk = await this.SeedConversationAsync(tenant, group, tenant.Account, []).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET kind = 1 WHERE id = '{talk}'").ConfigureAwait(true);
        Assert.Empty(await _store.CreateAsync(tenant.Id, New(tenant, "0902000003")).ConfigureAwait(true));
    }

    [Fact]
    public async Task TheSameNumberAddedAtTheSameMoment_MakesOneCustomer()
    {
        Tenant tenant = await this.SeedTenantAsync("race").ConfigureAwait(true);
        for (int i = 0; i < 15; i++)
        {
            string phone = "09030000" + i.ToString("00", CultureInfo.InvariantCulture);
            NewCustomer[] both = [New(tenant, phone), New(tenant, phone)];

            IReadOnlyList<Guid>[] answers = await Task.WhenAll(both.Select(c => Task.Run(() => _store!.CreateAsync(tenant.Id, c)))).ConfigureAwait(true);

            IReadOnlyList<Guid> refused = Assert.Single(answers, static a => a.Count > 0);
            Assert.Contains(refused[0], both.Select(static c => c.ContactId));
            Assert.Equal(1L, await this.ScalarAsync($"SELECT count(*) FROM omni_contact WHERE phone = '{phone}'").ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Details_AreWrittenAtTheVersionRead_AndRefusedOtherwise()
    {
        Tenant tenant = await this.SeedTenantAsync("details").ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(tenant, "Khách", null, s_now).ConfigureAwait(true);
        CustomerDetails first = new(0, 5, 6, 0, "a@b.vn", MemberGender.Other);

        CustomerDetailsWriteResult written = await _store!.SetDetailsAsync(tenant.Id, contact, first, s_now.AddHours(1)).ConfigureAwait(true);

        Assert.Equal(CustomerDetailsWriteStatus.Ok, written.Status);
        Assert.Equal(first with { Version = 1 }, written.Details);
        Assert.Equal(first with { Version = 1 }, (await _store.GetDetailsAsync(tenant.Id, contact).ConfigureAwait(true))?.Details);
        Assert.Equal(s_now.AddHours(1), await this.TimeAsync($"SELECT updated_at FROM omni_contact WHERE id = '{contact}'").ConfigureAwait(true));

        CustomerDetailsWriteResult stale = await _store.SetDetailsAsync(tenant.Id, contact, first with { Email = "c@d.vn" }, s_now.AddHours(2)).ConfigureAwait(true);
        Assert.Equal((CustomerDetailsWriteStatus.Stale, first with { Version = 1 }), (stale.Status, stale.Details!));

        Guid into = await this.SeedContactAsync(tenant, "Đích", null, s_now).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET merged_into_id = '{into}' WHERE id = '{contact}'").ConfigureAwait(true);
        Assert.Equal(CustomerDetailsWriteStatus.Merged, (await _store.SetDetailsAsync(tenant.Id, contact, first with { Version = 1 }, s_now).ConfigureAwait(true)).Status);

        await this.ExecAsync($"UPDATE omni_contact SET erased_at = now() WHERE id = '{into}'").ConfigureAwait(true);
        Assert.Equal(CustomerDetailsWriteStatus.NotFound, (await _store.SetDetailsAsync(tenant.Id, into, first, s_now).ConfigureAwait(true)).Status);
        Assert.Null((await _store.GetDetailsAsync(tenant.Id, into).ConfigureAwait(true))?.Details);
        Assert.Equal(CustomerDetailsWriteStatus.NotFound, (await _store.SetDetailsAsync(tenant.Id, Guid.CreateVersion7(), first, s_now).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task AMerge_KeepsTheSurvivorsDetails_AndFillsOnlyWhatTheyLack()
    {
        Tenant tenant = await this.SeedTenantAsync("merge").ConfigureAwait(true);
        Guid survivor = await this.SeedContactAsync(tenant, "Giữ", null, s_now).ConfigureAwait(true);
        Guid source = await this.SeedContactAsync(tenant, "Gộp", null, s_now).ConfigureAwait(true);
        Guid other = await this.SeedContactAsync(tenant, "Gộp 2", null, s_now).ConfigureAwait(true);
        _ = await this.SeedConversationAsync(tenant, survivor, tenant.Account, []).ConfigureAwait(true);
        _ = await this.SeedConversationAsync(tenant, source, tenant.Account, [], s_now.AddHours(3)).ConfigureAwait(true);
        _ = await _store!.SetDetailsAsync(tenant.Id, survivor, new CustomerDetails(0, 0, 0, 0, "keep@vn.vn", MemberGender.Unspecified), s_now).ConfigureAwait(true);
        _ = await _store.SetDetailsAsync(tenant.Id, source, new CustomerDetails(0, 1, 2, 1990, "lose@vn.vn", MemberGender.Unspecified), s_now).ConfigureAwait(true);
        _ = await _store.SetDetailsAsync(tenant.Id, other, new CustomerDetails(0, 3, 4, 1980, string.Empty, MemberGender.Female), s_now).ConfigureAwait(true);

        MergeContactsOutcome outcome = await new PostgresInboxStore(_runtime!)
            .MergeContactsAsync(tenant.Id, new MemberId(tenant.Member), survivor, [source, other], s_now)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        CustomerDetails merged = ((await _store.GetDetailsAsync(tenant.Id, survivor).ConfigureAwait(true))?.Details)!;
        // The birthday comes whole from one of them: the one with the smaller id.
        CustomerDetails expected = source.CompareTo(other) < 0
            ? new CustomerDetails(2, 1, 2, 1990, "keep@vn.vn", MemberGender.Female)
            : new CustomerDetails(2, 3, 4, 1980, "keep@vn.vn", MemberGender.Female);
        Assert.Equal(expected, merged);
        CustomerBookRow row = Assert.Single((await _store.ListAsync(tenant.Id, Assigner(tenant), new CustomerBookQuery(), null, 10).ConfigureAwait(true)).Customers);
        Assert.Equal((survivor, s_now.AddHours(3)), (row.ContactId, row.LastMessageAt!.Value));

        // A survivor that lacks nothing keeps everything, and its version does not move.
        Guid late = await this.SeedContactAsync(tenant, "Gộp 3", null, s_now).ConfigureAwait(true);
        _ = await _store.SetDetailsAsync(tenant.Id, late, new CustomerDetails(0, 9, 9, 1999, "late@vn.vn", MemberGender.Male), s_now).ConfigureAwait(true);
        _ = await new PostgresInboxStore(_runtime!).MergeContactsAsync(tenant.Id, new MemberId(tenant.Member), survivor, [late], s_now).ConfigureAwait(true);
        Assert.Equal(expected, (await _store.GetDetailsAsync(tenant.Id, survivor).ConfigureAwait(true))?.Details);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ByName_TheNextPage_StartsWhereThePageBeforeEnded_WhateverHappensToItsLastRow(bool ascending, bool erased)
    {
        Tenant tenant = await this.SeedTenantAsync("moved").ConfigureAwait(true);
        List<Guid> ids = [];
        foreach (char letter in "abcdef")
        {
            // As long as a name is ordered by, in characters of two code units: the longest key a page can end on.
            string name = letter + string.Concat(Enumerable.Repeat("😀", CustomerBookRules.NameKeyLength - 1));
            ids.Add(await this.SeedContactAsync(tenant, name, null, s_now).ConfigureAwait(true));
        }

        if (!ascending)
        {
            ids.Reverse();
        }

        CustomerBookQuery query = new() { Order = CustomerBookOrder.Name, Ascending = ascending };
        CustomerBookPage first = await _store!.ListAsync(tenant.Id, Assigner(tenant), query, null, 2).ConfigureAwait(true);
        Assert.Equal(ids.Take(2), first.Customers.Select(static c => c.ContactId));
        Assert.Equal(399, first.NextName.Length);

        await this.ExecAsync(erased
            ? $"UPDATE omni_contact SET display_name = '', erased_at = now() WHERE id = '{ids[1]}'"
            : $"UPDATE omni_contact SET display_name = '{(ascending ? "zz" : "0")}' WHERE id = '{ids[1]}'").ConfigureAwait(true);
        CustomerBookCursor after = new(first.Customers[^1].ContactId, first.NextPosition, first.NextName);
        CustomerBookPage second = await _store.ListAsync(tenant.Id, Assigner(tenant), query, after, 2).ConfigureAwait(true);

        Assert.Equal(ids.Skip(2).Take(2), second.Customers.Select(static c => c.ContactId));
    }

    [Fact]
    public async Task AGroup_HasNoDetails_AndNoneCanBeWritten()
    {
        Tenant tenant = await this.SeedTenantAsync("group-details").ConfigureAwait(true);
        Guid group = await this.SeedContactAsync(tenant, "Nhóm", null, s_now).ConfigureAwait(true);
        Guid talk = await this.SeedConversationAsync(tenant, group, tenant.Account, []).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET kind = 1 WHERE id = '{talk}'").ConfigureAwait(true);

        CustomerDetailsWriteResult written = await _store!.SetDetailsAsync(tenant.Id, group, new CustomerDetails(0, 1, 1, 2000, "g@vn.vn", MemberGender.Male), s_now).ConfigureAwait(true);

        Assert.Equal((CustomerDetailsWriteStatus.Group, null), (written.Status, written.Details));
        CustomerDetailsRead read = (await _store.GetDetailsAsync(tenant.Id, group).ConfigureAwait(true))!;
        Assert.Equal((true, new CustomerDetails(0, 0, 0, 0, string.Empty, MemberGender.Unspecified)), (read.IsGroup, read.Details));
    }

    [Fact]
    public async Task TheCount_StopsAtAThousand_AndSaysThatMoreMatch()
    {
        Tenant tenant = await this.SeedTenantAsync("cap").ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO omni_contact (organization_id, id, display_name) SELECT '{tenant.Id.Value}', gen_random_uuid(), 'K' FROM generate_series(1, {CustomerBookRules.CountCap})").ConfigureAwait(true);

        CustomerBookCount exact = await _store!.CountAsync(tenant.Id, Assigner(tenant), new CustomerBookQuery(), CustomerBookRules.CountCap).ConfigureAwait(true);
        _ = await this.SeedContactAsync(tenant, "K", null, s_now).ConfigureAwait(true);
        CustomerBookCount more = await _store.CountAsync(tenant.Id, Assigner(tenant), new CustomerBookQuery(), CustomerBookRules.CountCap).ConfigureAwait(true);

        Assert.Equal((new CustomerBookCount(1_000, false), new CustomerBookCount(1_000, true)), (exact, more));
    }

    [Fact]
    public async Task TheMigration_GivesContactsWithConversations_TheTimeOfTheirNewestMessage()
    {
        Tenant tenant = await this.SeedTenantAsync("backfill").ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(tenant, "Khách", null, s_now).ConfigureAwait(true);
        _ = await this.SeedConversationAsync(tenant, contact, tenant.Account, [], s_now.AddHours(-2)).ConfigureAwait(true);
        _ = await this.SeedConversationAsync(tenant, contact, tenant.Account, [], s_now.AddHours(-1)).ConfigureAwait(true);
        // As before the migration.
        await this.ExecAsync("UPDATE omni_contact SET last_message_at = NULL").ConfigureAwait(true);

        using Stream script = typeof(SqlMigrationRunner).Assembly.GetManifestResourceStream("Nx.Infrastructure.Migrations.Scripts.0059_customer_book.sql")!;
        using StreamReader reader = new(script);
        await this.ExecAsync(await reader.ReadToEndAsync().ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(s_now.AddHours(-1), await this.TimeAsync($"SELECT last_message_at FROM omni_contact WHERE id = '{contact}'").ConfigureAwait(true));
    }

    [Fact]
    public async Task Erasure_TakesTheDetails_AndTheExportOfTheCustomerHasThem()
    {
        Tenant tenant = await this.SeedTenantAsync("subject").ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(tenant, "Khách", "0901234567", s_now).ConfigureAwait(true);
        _ = await _store!.SetDetailsAsync(tenant.Id, contact, new CustomerDetails(0, 7, 8, 1999, "x@y.vn", MemberGender.Male), s_now).ConfigureAwait(true);

        DataSubjectExportContact exported = Assert.Single(await new PostgresDataSubjectExportReader(_runtime!).ListExportContactsAsync(tenant.Id, contact).ConfigureAwait(true));
        Assert.Equal(((short)7, (short)8, (short)1999, "x@y.vn", (short)1), (exported.BirthDay, exported.BirthMonth, exported.BirthYear, exported.Email, exported.Gender));

        await new PostgresDataSubjectErasureStore(_runtime!).ScrubContactAsync(tenant.Id, contact, s_now).ConfigureAwait(true);

        Assert.Equal(
            "0|0|0||0|2",
            await this.ScalarAsync($"SELECT birth_day || '|' || birth_month || '|' || birth_year || '|' || email || '|' || gender || '|' || details_version FROM omni_contact WHERE id = '{contact}'").ConfigureAwait(true));
    }

    private static CustomerBookScope Assigner(Tenant tenant) => new(tenant.Member, SeesEveryContact: true);

    private static NewCustomer New(Tenant tenant, string phone, CustomerDetails? details = null)
        => new(
            Guid.CreateVersion7(),
            "Khách mới",
            phone,
            details ?? new CustomerDetails(0, 0, 0, 0, string.Empty, MemberGender.Unspecified),
            tenant.Member,
            s_now);

    [Fact]
    public async Task NumberedPagesOfANarrowView_HoldTheCustomersItCounts_AndNoOthers()
    {
        Tenant tenant = await this.SeedTenantAsync("numbered").ConfigureAwait(true);
        Tenant other = await this.SeedTenantAsync("elsewhere").ConfigureAwait(true);
        Guid agent = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        for (int i = 0; i < 23; i++)
        {
            Guid contact = await this.SeedContactAsync(tenant, i % 2 == 0 ? "Lê An" : "Lê Bình", null, s_now.AddDays(-1)).ConfigureAwait(true);
            _ = await this.SeedConversationAsync(tenant, contact, tenant.Account, i % 3 == 0 ? [tenant.Member] : [agent]).ConfigureAwait(true);
        }

        _ = await this.SeedContactAsync(other, "Lê An", null, s_now.AddDays(-1)).ConfigureAwait(true);
        CustomerBookScope narrow = new(agent, SeesEveryContact: false);
        CustomerBookQuery query = new() { Order = CustomerBookOrder.Name, Ascending = true };

        List<Guid> byCursor = await this.PageAllAsync(tenant, narrow, query, 4).ConfigureAwait(true);
        List<Guid> byPage = [];
        for (int offset = 0; ; offset += 4)
        {
            CustomerBookPage page = await _store!.ListAsync(tenant.Id, narrow, query, null, 4, offset).ConfigureAwait(true);
            byPage.AddRange(page.Customers.Select(static c => c.ContactId));
            if (!page.HasMore)
            {
                break;
            }
        }

        Assert.Equal(15, byCursor.Count);
        Assert.Equal(byCursor, byPage);
        Assert.Equal(new CustomerBookCount(15, false), await _store!.CountAsync(tenant.Id, narrow, query, CustomerBookRules.CountCap).ConfigureAwait(true));
        Assert.Empty((await _store.ListAsync(tenant.Id, narrow, query, null, 4, 100).ConfigureAwait(true)).Customers);
    }

    private static string Sql(DateTimeOffset time) => time.ToString("yyyy-MM-dd HH:mm:ss.ffffffK", CultureInfo.InvariantCulture);

    private static string? Folded(string name)
    {
        string lower = name.ToLowerInvariant();
        return lower.Length == 0 ? null : lower.Replace('á', 'a').Replace('ì', 'i').Replace('ũ', 'u');
    }

    // Those with a value in the asked direction, then those without; equal values and missing ones by contact, same direction.
    private static Guid[] Sorted<TKey>(List<Seeded> rows, Func<Seeded, TKey?> key, bool ascending)
    {
        IEnumerable<Seeded> present = rows.Where(r => key(r) is not null);
        IEnumerable<Seeded> missing = rows.Where(r => key(r) is null);
        IEnumerable<Seeded> first = ascending
            ? present.OrderBy(key).ThenBy(static r => r.Contact)
            : present.OrderByDescending(key).ThenByDescending(static r => r.Contact);
        IEnumerable<Seeded> then = ascending ? missing.OrderBy(static r => r.Contact) : missing.OrderByDescending(static r => r.Contact);
        return [.. first.Concat(then).Select(static r => r.Contact)];
    }

    private async Task<List<Guid>> PageAllAsync(Tenant tenant, CustomerBookScope scope, CustomerBookQuery query, int size)
    {
        List<Guid> ids = [];
        CustomerBookCursor? after = null;
        for (int i = 0; i < 100; i++)
        {
            CustomerBookPage page = await _store!.ListAsync(tenant.Id, scope, query, after, size).ConfigureAwait(false);
            ids.AddRange(page.Customers.Select(static c => c.ContactId));
            if (!page.HasMore)
            {
                return ids;
            }

            after = new CustomerBookCursor(page.Customers[^1].ContactId, page.NextPosition, page.NextName);
        }

        throw new InvalidOperationException("The paging does not end.");
    }

    private async Task<Tenant> SeedTenantAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status, created_at) VALUES ('{organization.Value}', '{slug}', '{slug}', 1, now())").ConfigureAwait(false);
        Tenant tenant = new(organization, Guid.Empty, Guid.Empty, Guid.Empty);
        tenant = tenant with { Member = await this.SeedMemberAsync(tenant).ConfigureAwait(false) };
        tenant = tenant with { Account = await this.SeedAccountAsync(tenant, AssignedOnly, ChannelKind.ZaloPersonal).ConfigureAwait(false) };
        return tenant with { Stage = await this.SeedStageAsync(tenant, "Mới").ConfigureAwait(false) };
    }

    private async Task<Guid> SeedMemberAsync(Tenant tenant)
    {
        Guid member = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, created_at) VALUES ('{tenant.Id.Value}', '{member}', 'M', '{member:N}@book.vn', 0, 1, now())").ConfigureAwait(false);
        return member;
    }

    private async Task<Guid> SeedAccountAsync(Tenant tenant, int visibility, ChannelKind kind)
    {
        Guid account = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES ('{tenant.Id.Value}', '{account}', {(int)kind}, 'Kênh', 2, '{tenant.Member}')").ConfigureAwait(false);
        await this.ExecAsync($"INSERT INTO omni_routing_settings (organization_id, channel_account_id, visibility) VALUES ('{tenant.Id.Value}', '{account}', {visibility})").ConfigureAwait(false);
        return account;
    }

    private async Task<Guid> SeedStageAsync(Tenant tenant, string name)
    {
        Guid stage = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO omni_deal_stage (organization_id, id, name, created_at, updated_at) VALUES ('{tenant.Id.Value}', '{stage}', '{name}', now(), now())").ConfigureAwait(false);
        return stage;
    }

    private async Task<Guid> SeedTagAsync(Tenant tenant, string name)
    {
        Guid tag = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO omni_tag (organization_id, id, name, color_argb, created_at, updated_at) VALUES ('{tenant.Id.Value}', '{tag}', '{name}', 0, now(), now())").ConfigureAwait(false);
        return tag;
    }

    private Task TagAsync(Tenant tenant, Guid conversation, Guid tag)
        => this.ExecAsync($"INSERT INTO omni_conversation_tag (organization_id, conversation_id, tag_id, added_by, added_at) VALUES ('{tenant.Id.Value}', '{conversation}', '{tag}', '{tenant.Member}', now())");

    private async Task<Guid> SeedContactAsync(Tenant tenant, string name, string? phone, DateTimeOffset added, Guid? createdBy = null)
    {
        Guid contact = Guid.CreateVersion7();
        string number = phone is null ? "NULL" : $"'{phone}'";
        string maker = createdBy is { } member ? $"'{member}'" : "NULL";
        await this.ExecAsync($"INSERT INTO omni_contact (organization_id, id, display_name, phone, created_at, created_by_member_id) VALUES ('{tenant.Id.Value}', '{contact}', '{name}', {number}, '{Sql(added)}', {maker})").ConfigureAwait(false);
        return contact;
    }

    private async Task<Guid> SeedConversationAsync(Tenant tenant, Guid contact, Guid account, Guid[] assignees, DateTimeOffset? lastMessage = null)
    {
        Guid conversation = Guid.CreateVersion7();
        string members = string.Join(',', assignees.Select(static a => $"'{a}'"));
        await this.ExecAsync($"INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, last_message_at, assignee_member_ids) VALUES ('{tenant.Id.Value}', '{conversation}', '{account}', '{contact}', 't{++_threads}', 1, '{Sql(lastMessage ?? s_now.AddDays(-1))}', ARRAY[{members}]::uuid[])").ConfigureAwait(false);
        return conversation;
    }

    private Task SeedDealAsync(Tenant tenant, Guid contact, int outcome, Guid? stage = null, DateTimeOffset? closed = null)
    {
        string at = closed is { } time ? $"'{Sql(time)}'" : "NULL";
        string reason = outcome == Lost ? "1" : "0";
        return this.ExecAsync($"INSERT INTO omni_deal (organization_id, id, contact_id, stage_id, channel_account_id, outcome, lost_reason, opened_at, changed_at, closed_at) VALUES ('{tenant.Id.Value}', '{Guid.CreateVersion7()}', '{contact}', '{stage ?? tenant.Stage}', '{tenant.Account}', {outcome}, {reason}, now(), now(), {at})");
    }

    private async Task<object?> ScalarAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        return await command.ExecuteScalarAsync().ConfigureAwait(false);
    }

    private async Task<DateTimeOffset> TimeAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        using NpgsqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        _ = await reader.ReadAsync().ConfigureAwait(false);
        return await reader.GetFieldValueAsync<DateTimeOffset>(0).ConfigureAwait(false);
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private sealed record Tenant(OrganizationId Id, Guid Member, Guid Account, Guid Stage);

    private sealed record Seeded(Guid Contact, string Name, int Times, int? Bought, int Added, int? Message);
}
