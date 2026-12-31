// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Customers;
using Nx.Domain.Omnichannel.Deals;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Customers;
using Nx.Infrastructure.Persistence.Omnichannel.Deals;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Customers;

/// <summary>
/// The list of customers in care on PostgreSQL: who is in it, who sees whom, the filters at their borders, paging and the
/// totals. The store runs as <c>nx_runtime</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CustomerListStoreIntegrationTests : IAsyncLifetime
{
    private const int All = 1;
    private const int AssignedAndUnassigned = 2;
    private const int AssignedOnly = 3;

    private static readonly DateTimeOffset s_now = new(2026, 12, 29, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_endOfDay = new(2026, 12, 29, 17, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private PostgresCustomerListStore? _store;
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
        _store = new PostgresCustomerListStore(_runtime);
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
    public async Task OnlyCustomersInCare_AreListed_AndEachFilterHoldsItsBorders()
    {
        Tenant tenant = await this.SeedTenantAsync("borders").ConfigureAwait(true);
        TimeSpan tick = TimeSpan.FromMilliseconds(1);
        Guid overdue = await this.SeedCustomerAsync(tenant, followUp: s_now - tick).ConfigureAwait(true);
        Guid dueNow = await this.SeedCustomerAsync(tenant, followUp: s_now).ConfigureAwait(true);
        Guid dueAtEnd = await this.SeedCustomerAsync(tenant, followUp: s_endOfDay, deal: s_now.AddDays(-9)).ConfigureAwait(true);
        Guid tomorrow = await this.SeedCustomerAsync(tenant, followUp: s_endOfDay + tick).ConfigureAwait(true);
        Guid dealOnly = await this.SeedCustomerAsync(tenant, deal: s_now.AddDays(-1)).ConfigureAwait(true);

        // Nobody else is in the list.
        _ = await this.SeedCustomerAsync(tenant).ConfigureAwait(true);
        Guid won = await this.SeedCustomerAsync(tenant, deal: s_now).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_deal SET outcome = 1, closed_at = now() WHERE contact_id = '{won}'").ConfigureAwait(true);
        Guid done = await this.SeedCustomerAsync(tenant, followUp: s_now).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_follow_up SET done_at = now(), done_by_member_id = member_id WHERE contact_id = '{done}'").ConfigureAwait(true);
        Guid cancelled = await this.SeedCustomerAsync(tenant, followUp: s_now).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_follow_up SET cancelled_at = now() WHERE contact_id = '{cancelled}'").ConfigureAwait(true);
        Guid merged = await this.SeedCustomerAsync(tenant, followUp: s_now, deal: s_now).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET merged_into_id = '{dealOnly}' WHERE id = '{merged}'").ConfigureAwait(true);
        Guid erased = await this.SeedCustomerAsync(tenant, followUp: s_now, deal: s_now).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET erased_at = now() WHERE id = '{erased}'").ConfigureAwait(true);

        CustomerScope scope = Assigner(tenant.Member);

        Assert.Equal([overdue, dueNow, dueAtEnd, tomorrow, dealOnly], await this.PageAllAsync(tenant, scope, CustomerListFilter.All).ConfigureAwait(true));
        Assert.Equal([overdue], await this.PageAllAsync(tenant, scope, CustomerListFilter.Overdue).ConfigureAwait(true));
        Assert.Equal([dueNow, dueAtEnd], await this.PageAllAsync(tenant, scope, CustomerListFilter.Today).ConfigureAwait(true));
        Assert.Equal([dealOnly], await this.PageAllAsync(tenant, scope, CustomerListFilter.WithoutFollowUp).ConfigureAwait(true));
        CustomerTotals totals = await _store!.CountAsync(tenant.Id, scope, Guid.Empty).ConfigureAwait(true);
        Assert.Equal((5, 1, 2, 1), (totals.All, totals.Overdue, totals.Today, totals.WithoutFollowUp));
    }

    [Fact]
    public async Task AnAgent_SeesOnlyTheirCustomers_AndOpensAConversationTheySee()
    {
        Tenant tenant = await this.SeedTenantAsync("visible").ConfigureAwait(true);
        Guid agent = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid open = await this.SeedAccountAsync(tenant, All, ChannelKind.FacebookPage).ConfigureAwait(true);
        Guid shared = await this.SeedAccountAsync(tenant, AssignedAndUnassigned, ChannelKind.ZaloPersonal).ConfigureAwait(true);

        // Three conversations of one customer: the agent sees the older one assigned to them, not the newer one.
        Guid several = await this.SeedCustomerAsync(tenant, followUp: s_now, assignees: [agent], lastMessage: s_now.AddHours(-5)).ConfigureAwait(true);
        Guid seen = await this.ConversationOfAsync(several).ConfigureAwait(true);
        Guid hidden = await this.SeedConversationAsync(tenant, several, tenant.Account, [tenant.Member], s_now.AddHours(-1)).ConfigureAwait(true);
        Guid newest = await this.SeedConversationAsync(tenant, several, shared, [tenant.Member], s_now).ConfigureAwait(true);
        // The follow-up points at the conversation the agent does not see.
        await this.ExecAsync($"UPDATE omni_follow_up SET conversation_id = '{hidden}' WHERE contact_id = '{several}'").ConfigureAwait(true);

        Guid others = await this.SeedCustomerAsync(tenant, followUp: s_now.AddMinutes(1), deal: s_now, assignees: [tenant.Member]).ConfigureAwait(true);
        // Theirs by the follow-up, but they see no conversation of it.
        Guid unseen = await this.SeedCustomerAsync(tenant, followUp: s_now.AddMinutes(2), followUpFor: agent, assignees: [tenant.Member]).ConfigureAwait(true);
        Guid forAll = await this.SeedCustomerAsync(tenant, deal: s_now.AddDays(-2), account: open).ConfigureAwait(true);
        Guid unassigned = await this.SeedCustomerAsync(tenant, deal: s_now.AddDays(-1), account: shared).ConfigureAwait(true);
        Guid forTheirs = await this.SeedCustomerAsync(tenant, followUp: s_now.AddHours(1), followUpFor: agent, account: open).ConfigureAwait(true);

        CustomerScope asAgent = Agent(agent);
        CustomerPage page = await _store!.ListAsync(tenant.Id, asAgent, CustomerListFilter.All, Guid.Empty, Guid.Empty, null, 50).ConfigureAwait(true);

        Assert.Equal([several, forTheirs, forAll, unassigned], page.Customers.Select(static c => c.ContactId));
        CustomerRecord row = page.Customers[0];
        Assert.Equal((seen, ChannelKind.ZaloPersonal, s_now.AddHours(-5)), (row.ConversationId, row.ChannelKind, row.LastMessageAt!.Value));
        Assert.Equal([agent], row.AssigneeMemberIds);
        Assert.Equal(ChannelKind.FacebookPage, page.Customers[2].ChannelKind);
        await this.AssertTotalsMatchPagingAsync(tenant, asAgent).ConfigureAwait(true);

        // The assigner sees all of them, and the follow-up's own conversation although a newer one exists.
        CustomerScope asAssigner = Assigner(tenant.Member);
        CustomerPage every = await _store.ListAsync(tenant.Id, asAssigner, CustomerListFilter.All, Guid.Empty, Guid.Empty, null, 50).ConfigureAwait(true);
        Assert.Equal([several, others, unseen, forTheirs, forAll, unassigned], every.Customers.Select(static c => c.ContactId));
        Assert.Equal(hidden, every.Customers[0].ConversationId);
        await this.AssertTotalsMatchPagingAsync(tenant, asAssigner).ConfigureAwait(true);

        // Without a follow-up to follow, the most recently active direct conversation; a newer group one is not it.
        await this.ExecAsync($"UPDATE omni_follow_up SET cancelled_at = now() WHERE contact_id = '{several}'").ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO omni_deal (organization_id, id, contact_id, stage_id, channel_account_id, opened_at, changed_at) VALUES ('{tenant.Id.Value}', '{Guid.CreateVersion7()}', '{several}', '{tenant.Stage}', '{tenant.Account}', now(), '{Sql(s_now.AddDays(-3))}')").ConfigureAwait(true);
        Guid group = await this.SeedConversationAsync(tenant, several, open, [], s_now.AddHours(2)).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET kind = 1 WHERE id = '{group}'").ConfigureAwait(true);
        every = await _store.ListAsync(tenant.Id, asAssigner, CustomerListFilter.WithoutFollowUp, Guid.Empty, Guid.Empty, null, 50).ConfigureAwait(true);
        Assert.Equal((several, newest), (every.Customers[0].ContactId, every.Customers[0].ConversationId));

        // Mine: the follow-up is for the caller, or a conversation of the contact is assigned to them.
        CustomerScope mineAgent = Agent(agent) with { Mine = true };
        CustomerScope mineAssigner = Assigner(agent) with { Mine = true };
        Assert.Equal([forTheirs, several], await this.PageAllAsync(tenant, mineAgent, CustomerListFilter.All).ConfigureAwait(true));
        Assert.Equal([unseen, forTheirs, several], await this.PageAllAsync(tenant, mineAssigner, CustomerListFilter.All).ConfigureAwait(true));
        await this.AssertTotalsMatchPagingAsync(tenant, mineAgent).ConfigureAwait(true);
        await this.AssertTotalsMatchPagingAsync(tenant, mineAssigner).ConfigureAwait(true);
    }

    [Fact]
    public async Task ACustomerWithoutConversation_IsSeenByTheMemberWhoAddedThem()
    {
        Tenant tenant = await this.SeedTenantAsync("added").ConfigureAwait(true);
        Guid agent = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid contact = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO omni_contact (organization_id, id, display_name, created_by_member_id) VALUES ('{tenant.Id.Value}', '{contact}', 'Khách', '{agent}')").ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO omni_deal (organization_id, id, contact_id, stage_id, channel_account_id, opened_at, changed_at) VALUES ('{tenant.Id.Value}', '{Guid.CreateVersion7()}', '{contact}', '{tenant.Stage}', '{tenant.Account}', now(), now())").ConfigureAwait(true);

        Assert.Equal([contact], await this.PageAllAsync(tenant, Agent(agent), CustomerListFilter.All).ConfigureAwait(true));
        Assert.Empty(await this.PageAllAsync(tenant, Agent(tenant.Member), CustomerListFilter.All).ConfigureAwait(true));
    }

    [Fact]
    public async Task TheStepFilter_AndTheStepTotals_CountOpenDealsOnly()
    {
        Tenant tenant = await this.SeedTenantAsync("steps").ConfigureAwait(true);
        Guid second = await this.SeedStageAsync(tenant, "Báo giá").ConfigureAwait(true);
        Guid first1 = await this.SeedCustomerAsync(tenant, deal: s_now.AddDays(-3), amount: 100).ConfigureAwait(true);
        Guid first2 = await this.SeedCustomerAsync(tenant, deal: s_now.AddDays(-2), amount: null).ConfigureAwait(true);
        Guid other = await this.SeedCustomerAsync(tenant, followUp: s_now, deal: s_now, amount: 7_000_000_000).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_deal SET stage_id = '{second}' WHERE contact_id = '{other}'").ConfigureAwait(true);
        _ = await this.SeedCustomerAsync(tenant, followUp: s_now.AddMinutes(1)).ConfigureAwait(true);
        CustomerScope scope = Assigner(tenant.Member);

        Assert.Equal([first1, first2], await this.PageAllAsync(tenant, scope, CustomerListFilter.All, tenant.Stage).ConfigureAwait(true));
        Assert.Equal([other], await this.PageAllAsync(tenant, scope, CustomerListFilter.Today, second).ConfigureAwait(true));
        Assert.Empty(await this.PageAllAsync(tenant, scope, CustomerListFilter.All, Guid.CreateVersion7()).ConfigureAwait(true));
        CustomerTotals totals = await _store!.CountAsync(tenant.Id, scope, Guid.Empty).ConfigureAwait(true);
        Assert.Equal(
            new[] { new CustomerStageTotal(tenant.Stage, 2, 100), new CustomerStageTotal(second, 1, 7_000_000_000) }.OrderBy(static s => s.StageId),
            totals.Stages.OrderBy(static s => s.StageId));
    }

    [Fact]
    public async Task Paging_GivesEveryCustomerOnce_InOrder_ThroughEqualTimes()
    {
        Tenant tenant = await this.SeedTenantAsync("paging").ConfigureAwait(true);
        List<Guid> withFollowUp = [];
        for (int i = 0; i < 3; i++)
        {
            withFollowUp.Add(await this.SeedCustomerAsync(tenant, followUp: s_now.AddHours(1)).ConfigureAwait(true));
        }

        // Older than every follow-up, so only the two groups put them after.
        List<Guid> without = [];
        for (int i = 0; i < 4; i++)
        {
            without.Add(await this.SeedCustomerAsync(tenant, deal: s_now.AddDays(-30)).ConfigureAwait(true));
        }

        // Times within one millisecond are one time, as a client can only send whole milliseconds back.
        List<Guid> ordered = [.. without.Order()];
        for (int i = 0; i < ordered.Count; i++)
        {
            await this.ExecAsync($"UPDATE omni_deal SET changed_at = '{Sql(s_now.AddDays(-30).AddTicks((ordered.Count - i) * 100))}' WHERE contact_id = '{ordered[i]}'").ConfigureAwait(true);
        }

        Guid latest = await this.SeedCustomerAsync(tenant, deal: s_now).ConfigureAwait(true);
        Guid earliest = await this.SeedCustomerAsync(tenant, followUp: s_now.AddHours(-1), deal: s_now).ConfigureAwait(true);
        List<Guid> expected = [earliest, .. withFollowUp.Order(), .. ordered, latest];

        foreach (int size in new[] { 1, 2, 4, 50 })
        {
            Assert.Equal(expected, await this.PageAllAsync(tenant, Assigner(tenant.Member), CustomerListFilter.All, size: size).ConfigureAwait(true));
        }

        CustomerPage exact = await _store!.ListAsync(tenant.Id, Assigner(tenant.Member), CustomerListFilter.All, Guid.Empty, Guid.Empty, null, expected.Count).ConfigureAwait(true);
        CustomerPage oneShort = await _store.ListAsync(tenant.Id, Assigner(tenant.Member), CustomerListFilter.All, Guid.Empty, Guid.Empty, null, expected.Count - 1).ConfigureAwait(true);
        Assert.Equal((false, expected.Count), (exact.HasMore, exact.Customers.Count));
        Assert.Equal((true, expected.Count - 1), (oneShort.HasMore, oneShort.Customers.Count));
    }

    [Fact]
    public async Task ARow_CarriesTheNameTheDealAndTheFollowUp()
    {
        Tenant tenant = await this.SeedTenantAsync("row").ConfigureAwait(true);
        Guid contact = await this.SeedCustomerAsync(tenant, followUp: s_now.AddHours(2), deal: s_now.AddDays(-1), amount: 250).ConfigureAwait(true);

        CustomerRecord row = Assert.Single((await _store!.ListAsync(tenant.Id, Assigner(tenant.Member), CustomerListFilter.All, Guid.Empty, Guid.Empty, null, 10).ConfigureAwait(true)).Customers);

        Assert.Equal((contact, "Khách"), (row.ContactId, row.DisplayName));
        Assert.Equal((contact, tenant.Stage, "cần", 250L, s_now.AddDays(-1)), (row.Deal!.ContactId, row.Deal.StageId, row.Deal.Need, row.Deal.Amount!.Value, row.Deal.ChangedAt));
        Assert.Equal((contact, row.ConversationId, "gọi", tenant.Member, s_now.AddHours(2)), (row.FollowUp!.ContactId, row.FollowUp.ConversationId, row.FollowUp.Note, row.FollowUp.MemberId, row.FollowUp.DueAt));
    }

    [Fact]
    public async Task EveryStatement_StaysInsideItsOrganization()
    {
        Tenant mine = await this.SeedTenantAsync("mine").ConfigureAwait(true);
        Tenant theirs = await this.SeedTenantAsync("theirs").ConfigureAwait(true);
        Guid ours = await this.SeedCustomerAsync(mine, followUp: s_now, deal: s_now, amount: 1).ConfigureAwait(true);
        Guid foreign = await this.SeedCustomerAsync(theirs, followUp: s_now.AddHours(-1), deal: s_now, amount: 1000).ConfigureAwait(true);
        _ = await this.SeedCustomerAsync(theirs, deal: s_now).ConfigureAwait(true);

        // As the superuser, which row-level security does not bind: each statement must filter by itself.
        PostgresCustomerListStore unbound = new(_admin!);
        foreach (PostgresCustomerListStore store in new[] { unbound, _store! })
        {
            CustomerPage page = await store.ListAsync(mine.Id, Assigner(mine.Member), CustomerListFilter.All, Guid.Empty, Guid.Empty, null, 50).ConfigureAwait(true);
            CustomerTotals totals = await store.CountAsync(mine.Id, Assigner(mine.Member), Guid.Empty).ConfigureAwait(true);

            Assert.Equal([ours], page.Customers.Select(static c => c.ContactId));
            Assert.Equal((1, 0, 1, 0), (totals.All, totals.Overdue, totals.Today, totals.WithoutFollowUp));
            Assert.Equal([new CustomerStageTotal(mine.Stage, 1, 1)], totals.Stages);
            Assert.Empty((await store.ListAsync(mine.Id, Assigner(mine.Member), CustomerListFilter.All, theirs.Stage, Guid.Empty, null, 50).ConfigureAwait(true)).Customers);
        }

        Assert.NotEqual(ours, foreign);
    }

    [Fact]
    public async Task PerPipelineAndClosed_TheTotalsEqualWhatPagingFinds_ForAManagerAndAnAgent()
    {
        Tenant tenant = await this.SeedTenantAsync("pipelines").ConfigureAwait(true);
        Tenant other = await this.SeedTenantAsync("pipelines-other").ConfigureAwait(true);
        Guid agent = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        PostgresDealPipelineStore pipelines = new(_runtime!);
        DealActor manager = new(tenant.Member, ManagesAll: true, OwnsPipelines: true);
        Guid second = (await pipelines.UpsertAsync(
            tenant.Id,
            manager,
            new DealPipelineDraft(Guid.Empty, "Đại lý", Personal: false, ForEverybody: true, []),
            s_now,
            AuditLogEntry.Create(tenant.Id, new MemberId(tenant.Member), AuditAction.DealPipelinesChanged, s_now)).ConfigureAwait(true)).PipelineId;
        IReadOnlyList<DealPipelineRecord> listed = await pipelines.ListAsync(tenant.Id, manager, false, s_now).ConfigureAwait(true);
        Guid first = listed.Single(static p => p.IsDefault).Id;
        Tenant elsewhere = tenant with { Stage = listed.Single(p => p.Id == second).Stages[0].Id };

        List<Guid> wonInFirst = [];
        List<Guid> lostInSecond = [];
        for (int i = 0; i < 4; i++)
        {
            // Every other customer is the agent's.
            Guid[] assignees = i % 2 == 0 ? [agent] : [tenant.Member];
            _ = await this.SeedCustomerAsync(tenant, deal: s_now.AddDays(-i), amount: 1, assignees: assignees).ConfigureAwait(true);
            _ = await this.SeedCustomerAsync(elsewhere, deal: s_now.AddDays(-i), followUp: s_now, amount: 10, assignees: assignees).ConfigureAwait(true);
            wonInFirst.Add(await this.SeedCustomerAsync(tenant, deal: s_now, assignees: assignees).ConfigureAwait(true));
            lostInSecond.Add(await this.SeedCustomerAsync(elsewhere, deal: s_now, assignees: assignees).ConfigureAwait(true));
            await this.CloseAsync(wonInFirst[i], outcome: 1, s_now.AddHours(-i)).ConfigureAwait(true);
            await this.CloseAsync(lostInSecond[i], outcome: 2, s_now.AddHours(-i)).ConfigureAwait(true);
        }

        _ = await this.SeedCustomerAsync(tenant, followUp: s_now, assignees: [agent]).ConfigureAwait(true);

        // Closed too long ago, closed by a merge, and another organization's: never listed or counted.
        Guid old = await this.SeedCustomerAsync(tenant, deal: s_now).ConfigureAwait(true);
        await this.CloseAsync(old, outcome: 1, s_now - CustomerListRules.ClosedWindow - TimeSpan.FromMinutes(1)).ConfigureAwait(true);
        Guid merged = await this.SeedCustomerAsync(tenant, deal: s_now).ConfigureAwait(true);
        await this.CloseAsync(merged, outcome: 2, s_now).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_deal SET lost_reason = {(int)DealLostReason.Merged} WHERE contact_id = '{merged}'").ConfigureAwait(true);
        Guid foreign = await this.SeedCustomerAsync(other, deal: s_now).ConfigureAwait(true);
        await this.CloseAsync(foreign, outcome: 1, s_now).ConfigureAwait(true);

        foreach ((CustomerScope scope, int open, int closed) in new[] { (Assigner(tenant.Member), 4, 4), (Agent(agent), 2, 2) })
        {
            foreach (Guid pipeline in new[] { Guid.Empty, first, second })
            {
                CustomerTotals totals = await _store!.CountAsync(tenant.Id, scope, pipeline).ConfigureAwait(true);
                CustomerPage cared = await _store.ListAsync(tenant.Id, scope, CustomerListFilter.All, Guid.Empty, pipeline, null, 50).ConfigureAwait(true);
                Assert.Equal(cared.Customers.Count, totals.All);
                Assert.Equal(1, totals.WithoutDeal);
                Assert.Equal(cared.Customers.Count(static c => c.Deal is not null), totals.Stages.Sum(static s => s.OpenDeals));
                Assert.Equal((pipeline == Guid.Empty ? 2 * open : open) + (pipeline == Guid.Empty ? 1 : 0), totals.All);

                List<Guid> won = await this.PageClosedAsync(tenant, scope, DealOutcome.Won, pipeline).ConfigureAwait(true);
                List<Guid> lost = await this.PageClosedAsync(tenant, scope, DealOutcome.Lost, pipeline).ConfigureAwait(true);
                Assert.Equal((totals.Won, totals.Lost), (won.Count, lost.Count));
                Assert.Equal((pipeline == second ? 0 : closed, pipeline == first ? 0 : closed), (won.Count, lost.Count));
                Assert.Equal(won, wonInFirst.Where(won.Contains));
            }
        }

        // As the superuser each statement filters by itself, also for another organization's pipeline.
        PostgresCustomerListStore unbound = new(_admin!);
        Assert.Empty((await unbound.ListAsync(other.Id, Assigner(other.Member), CustomerListFilter.All, Guid.Empty, second, null, 50).ConfigureAwait(true)).Customers);
        CustomerTotals theirs = await unbound.CountAsync(other.Id, Assigner(other.Member), second).ConfigureAwait(true);
        Assert.Equal((0, 0, 0), (theirs.All, theirs.Won, theirs.Lost));
        Assert.Empty((await unbound.ListClosedAsync(other.Id, Assigner(other.Member), DealOutcome.Won, second, s_now - CustomerListRules.ClosedWindow, null, 50).ConfigureAwait(true)).Customers);
    }

    private Task CloseAsync(Guid contact, int outcome, DateTimeOffset at)
        => this.ExecAsync($"UPDATE omni_deal SET outcome = {outcome}, closed_at = '{Sql(at)}' WHERE contact_id = '{contact}'");

    private async Task<List<Guid>> PageClosedAsync(Tenant tenant, CustomerScope scope, DealOutcome outcome, Guid pipelineId)
    {
        List<Guid> ids = [];
        ClosedDealCursor? after = null;
        for (int i = 0; i < 100; i++)
        {
            CustomerPage page = await _store!
                .ListClosedAsync(tenant.Id, scope, outcome, pipelineId, s_now - CustomerListRules.ClosedWindow, after, 1)
                .ConfigureAwait(false);
            ids.AddRange(page.Customers.Select(static c => c.ContactId));
            if (!page.HasMore)
            {
                return ids;
            }

            DealRecord last = page.Customers[^1].Deal!;
            after = new ClosedDealCursor(Milliseconds(last.ClosedAt!.Value), last.Id);
        }

        throw new InvalidOperationException("The paging does not end.");
    }

    private static CustomerScope Assigner(Guid member) => new(member, SeesEveryContact: true, Mine: false, s_now, s_endOfDay);

    private static CustomerScope Agent(Guid member) => new(member, SeesEveryContact: false, Mine: false, s_now, s_endOfDay);

    private static string Sql(DateTimeOffset time) => time.ToString("yyyy-MM-dd HH:mm:ss.ffffffK", CultureInfo.InvariantCulture);

    private static DateTimeOffset Milliseconds(DateTimeOffset time) => DateTimeOffset.FromUnixTimeMilliseconds(time.ToUnixTimeMilliseconds());

    // Reads page after page, each asked for as a client asks: after the last row, in whole milliseconds.
    private async Task<List<Guid>> PageAllAsync(Tenant tenant, CustomerScope scope, CustomerListFilter filter, Guid stageId = default, int size = 2)
    {
        List<Guid> ids = [];
        CustomerCursor? after = null;
        for (int i = 0; i < 100; i++)
        {
            CustomerPage page = await _store!.ListAsync(tenant.Id, scope, filter, stageId, Guid.Empty, after, size).ConfigureAwait(false);
            ids.AddRange(page.Customers.Select(static c => c.ContactId));
            if (!page.HasMore)
            {
                return ids;
            }

            CustomerRecord last = page.Customers[^1];
            after = last.FollowUp is { } followUp
                ? new CustomerCursor(true, Milliseconds(followUp.DueAt), last.ContactId)
                : new CustomerCursor(false, Milliseconds(last.Deal!.ChangedAt), last.ContactId);
        }

        throw new InvalidOperationException("The paging does not end.");
    }

    private async Task AssertTotalsMatchPagingAsync(Tenant tenant, CustomerScope scope)
    {
        CustomerTotals totals = await _store!.CountAsync(tenant.Id, scope, Guid.Empty).ConfigureAwait(false);
        int[] counted = [totals.All, totals.Overdue, totals.Today, totals.WithoutFollowUp];
        int[] paged = new int[4];
        foreach (CustomerListFilter filter in Enum.GetValues<CustomerListFilter>())
        {
            paged[(int)filter] = (await this.PageAllAsync(tenant, scope, filter).ConfigureAwait(false)).Count;
        }

        Assert.Equal(paged, counted);
        int onSteps = 0;
        foreach (CustomerStageTotal step in totals.Stages)
        {
            Assert.Equal(step.OpenDeals, (await this.PageAllAsync(tenant, scope, CustomerListFilter.All, step.StageId).ConfigureAwait(false)).Count);
            onSteps += step.OpenDeals;
        }

        Assert.Equal(await this.CountDealsAsync(tenant, scope).ConfigureAwait(false), onSteps);
    }

    private async Task<int> CountDealsAsync(Tenant tenant, CustomerScope scope)
    {
        CustomerPage page = await _store!.ListAsync(tenant.Id, scope, CustomerListFilter.All, Guid.Empty, Guid.Empty, null, 50).ConfigureAwait(false);
        return page.Customers.Count(static c => c.Deal is not null);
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
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, created_at) VALUES ('{tenant.Id.Value}', '{member}', 'M', '{member:N}@care.vn', 0, 1, now())").ConfigureAwait(false);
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

    // A contact with one direct conversation, and a deal or follow-up when their time is given.
    private async Task<Guid> SeedCustomerAsync(
        Tenant tenant,
        DateTimeOffset? followUp = null,
        DateTimeOffset? deal = null,
        long? amount = null,
        Guid? followUpFor = null,
        Guid? account = null,
        Guid[]? assignees = null,
        DateTimeOffset? lastMessage = null)
    {
        Guid contact = Guid.CreateVersion7();
        Guid channel = account ?? tenant.Account;
        await this.ExecAsync($"INSERT INTO omni_contact (organization_id, id, display_name) VALUES ('{tenant.Id.Value}', '{contact}', 'Khách')").ConfigureAwait(false);
        Guid conversation = await this.SeedConversationAsync(tenant, contact, channel, assignees ?? [], lastMessage ?? s_now.AddDays(-1)).ConfigureAwait(false);
        if (deal is { } changed)
        {
            string value = amount?.ToString(CultureInfo.InvariantCulture) ?? "NULL";
            await this.ExecAsync($"INSERT INTO omni_deal (organization_id, id, contact_id, stage_id, channel_account_id, need, amount, opened_at, changed_at) VALUES ('{tenant.Id.Value}', '{Guid.CreateVersion7()}', '{contact}', '{tenant.Stage}', '{channel}', 'cần', {value}, now(), '{Sql(changed)}')").ConfigureAwait(false);
        }

        if (followUp is { } due)
        {
            Guid member = followUpFor ?? tenant.Member;
            await this.ExecAsync($"INSERT INTO omni_follow_up (organization_id, id, contact_id, conversation_id, kind, note, due_at, member_id, created_by_member_id, created_at) VALUES ('{tenant.Id.Value}', '{Guid.CreateVersion7()}', '{contact}', '{conversation}', 2, 'gọi', '{Sql(due)}', '{member}', '{member}', now())").ConfigureAwait(false);
        }

        return contact;
    }

    private async Task<Guid> SeedConversationAsync(Tenant tenant, Guid contact, Guid account, Guid[] assignees, DateTimeOffset lastMessage)
    {
        Guid conversation = Guid.CreateVersion7();
        string members = string.Join(',', assignees.Select(static a => $"'{a}'"));
        await this.ExecAsync($"INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, last_message_at, assignee_member_ids) VALUES ('{tenant.Id.Value}', '{conversation}', '{account}', '{contact}', 't{++_threads}', 1, '{Sql(lastMessage)}', ARRAY[{members}]::uuid[])").ConfigureAwait(false);
        return conversation;
    }

    private async Task<Guid> ConversationOfAsync(Guid contact)
    {
        using NpgsqlCommand command = _admin!.CreateCommand($"SELECT id FROM omni_conversation WHERE contact_id = '{contact}'");
        return (Guid)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private sealed record Tenant(OrganizationId Id, Guid Member, Guid Account, Guid Stage);
}
