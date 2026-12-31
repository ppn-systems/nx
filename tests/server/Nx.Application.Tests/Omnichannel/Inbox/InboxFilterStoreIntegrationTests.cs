// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbox;

/// <summary>
/// The filtered inbox on PostgreSQL: each filter, filters together, order and paging, who sees what, organizations and
/// counts. The store runs as <c>nx_runtime</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class InboxFilterStoreIntegrationTests : IAsyncLifetime
{
    private const int All = 1;
    private const int AssignedAndUnassigned = 2;
    private const int AssignedOnly = 3;

    private static readonly DateTimeOffset s_now = new(2026, 12, 29, 8, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private PostgresInboxFilterStore? _store;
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
        _store = new PostgresInboxFilterStore(_runtime);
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
    public async Task NotAnswered_IsWhatTheCareReportCounts_LongestWaitingFirst()
    {
        Tenant t = await this.SeedTenantAsync("waiting").ConfigureAwait(true);
        Guid recent = await this.SeedAsync(t, new() { Waiting = s_now.AddMinutes(-1), At = s_now.AddMinutes(-1) }).ConfigureAwait(true);
        Guid longest = await this.SeedAsync(t, new() { Waiting = s_now.AddDays(-3), At = s_now }).ConfigureAwait(true);
        _ = await this.SeedAsync(t, new() { At = s_now }).ConfigureAwait(true);
        // A group has no customer who waits.
        _ = await this.SeedAsync(t, new() { Waiting = s_now.AddDays(-9), Group = true }).ConfigureAwait(true);

        Assert.Equal([longest, recent], await this.PageAllAsync(t, new() { NotAnswered = true }).ConfigureAwait(true));
        Assert.Equal(2, (await this.CountAsync(t).ConfigureAwait(true)).NotAnswered);
    }

    [Fact]
    public async Task Unread_IsACustomerMessageAfterTheCallersReadPosition_OrAMarkSetByHand()
    {
        Tenant t = await this.SeedTenantAsync("unread").ConfigureAwait(true);
        Guid other = await this.SeedMemberAsync(t).ConfigureAwait(true);
        Guid never = await this.SeedAsync(t, new() { At = s_now.AddMinutes(-1), Inbound = 1 }).ConfigureAwait(true);
        Guid after = await this.SeedAsync(t, new() { At = s_now.AddMinutes(-2), Inbound = 3, ReadUpTo = 2 }).ConfigureAwait(true);
        Guid byHand = await this.SeedAsync(t, new() { At = s_now.AddMinutes(-3), Inbound = 1, ReadUpTo = 1, ManualUnread = true }).ConfigureAwait(true);
        Guid readByAnother = await this.SeedAsync(t, new() { At = s_now.AddMinutes(-4), Inbound = 2 }).ConfigureAwait(true);
        await this.ReadAsync(t, readByAnother, other, 2).ConfigureAwait(true);
        _ = await this.SeedAsync(t, new() { At = s_now, Inbound = 2, ReadUpTo = 2 }).ConfigureAwait(true);
        // What the organization itself wrote is not unread, also after a customer message that was read.
        _ = await this.SeedAsync(t, new() { At = s_now, Inbound = 1, Outbound = 1, ReadUpTo = 1 }).ConfigureAwait(true);
        _ = await this.SeedAsync(t, new() { At = s_now, Outbound = 2 }).ConfigureAwait(true);

        Assert.Equal([never, after, byHand, readByAnother], await this.PageAllAsync(t, new() { Unread = true }).ConfigureAwait(true));
        Assert.Equal(4, (await this.CountAsync(t).ConfigureAwait(true)).Unread);
    }

    [Fact]
    public async Task Phone_Assignee_Nobody_Tags_Accounts_Dates_AndStep_EachFilter()
    {
        Tenant t = await this.SeedTenantAsync("each").ConfigureAwait(true);
        Guid other = await this.SeedMemberAsync(t).ConfigureAwait(true);
        Guid account = await this.SeedAccountAsync(t, All).ConfigureAwait(true);
        Guid third = await this.SeedAccountAsync(t, All).ConfigureAwait(true);
        Guid red = await this.SeedTagAsync(t).ConfigureAwait(true);
        Guid blue = await this.SeedTagAsync(t).ConfigureAwait(true);
        Guid stage = await this.SeedStageAsync(t).ConfigureAwait(true);
        Guid next = await this.SeedStageAsync(t).ConfigureAwait(true);

        Guid a = await this.SeedAsync(t, new() { At = s_now.AddDays(-1), Phone = "0900000000", Assignees = [t.Member], Tags = [red], Stage = stage }).ConfigureAwait(true);
        Guid b = await this.SeedAsync(t, new() { At = s_now.AddDays(-2), Phone = "", Assignees = [other, t.Member], Tags = [blue], Account = account }).ConfigureAwait(true);
        Guid c = await this.SeedAsync(t, new() { At = s_now.AddDays(-3), Tags = [red, blue], Account = third, Stage = next }).ConfigureAwait(true);
        Guid d = await this.SeedAsync(t, new() { At = s_now.AddDays(-4), Assignees = [other] }).ConfigureAwait(true);
        Guid silent = await this.SeedAsync(t, new()).ConfigureAwait(true);
        // A closed deal on the step is not an open one.
        Guid won = await this.SeedAsync(t, new() { At = s_now.AddDays(-5), Stage = stage }).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_deal SET outcome = 1, closed_at = now() WHERE contact_id = (SELECT contact_id FROM omni_conversation WHERE id = '{won}')").ConfigureAwait(true);

        Assert.Equal([a, b, c, d, won, silent], await this.PageAllAsync(t, new()).ConfigureAwait(true));
        Assert.Equal([a], await this.PageAllAsync(t, new() { HasPhone = true }).ConfigureAwait(true));
        Assert.Equal([b, c, d, won, silent], await this.PageAllAsync(t, new() { HasPhone = false }).ConfigureAwait(true));
        Assert.Equal([b, d], await this.PageAllAsync(t, new() { AssigneeMemberId = other }).ConfigureAwait(true));
        Assert.Equal([c, won, silent], await this.PageAllAsync(t, new() { Unassigned = true }).ConfigureAwait(true));
        Assert.Equal([a, c], await this.PageAllAsync(t, new() { TagIds = [red] }).ConfigureAwait(true));
        Assert.Equal([a, b, c], await this.PageAllAsync(t, new() { TagIds = [red, blue] }).ConfigureAwait(true));
        Assert.Equal([b], await this.PageAllAsync(t, new() { ChannelAccountIds = [account] }).ConfigureAwait(true));
        Assert.Equal([b, c], await this.PageAllAsync(t, new() { ChannelAccountIds = [account, third] }).ConfigureAwait(true));
        Assert.Equal([a, b], await this.PageAllAsync(t, new() { LastMessageFrom = s_now.AddDays(-2) }).ConfigureAwait(true));
        Assert.Equal([d, won], await this.PageAllAsync(t, new() { LastMessageTo = s_now.AddDays(-3) }).ConfigureAwait(true));
        Assert.Equal([a], await this.PageAllAsync(t, new() { StageId = stage }).ConfigureAwait(true));
        Assert.Equal([c], await this.PageAllAsync(t, new() { StageId = next }).ConfigureAwait(true));

        // Together every one must hold.
        Assert.Equal([c], await this.PageAllAsync(t, new() { TagIds = [red], Unassigned = true, LastMessageTo = s_now.AddDays(-2) }).ConfigureAwait(true));
        Assert.Equal([b], await this.PageAllAsync(t, new() { AssigneeMemberId = t.Member, HasPhone = false, TagIds = [blue] }).ConfigureAwait(true));
        Assert.Empty(await this.PageAllAsync(t, new() { AssigneeMemberId = other, HasPhone = true }).ConfigureAwait(true));

        // The counts have the account filter.
        Assert.Equal(3, (await this.CountAsync(t).ConfigureAwait(true)).Unassigned);
        Assert.Equal(1, (await this.CountAsync(t, false, third).ConfigureAwait(true)).Unassigned);
        Assert.Equal(0, (await this.CountAsync(t, false, account).ConfigureAwait(true)).Unassigned);
    }

    [Fact]
    public async Task TheUpperDateBound_IsLeftOut_AndTheLowerOneIsNot()
    {
        Tenant t = await this.SeedTenantAsync("bounds").ConfigureAwait(true);
        DateTimeOffset midnight = s_now.Date;
        _ = await this.SeedAsync(t, new() { At = midnight }).ConfigureAwait(true);
        // One microsecond before.
        Guid before = await this.SeedAsync(t, new() { At = midnight.AddTicks(-10) }).ConfigureAwait(true);
        Guid first = await this.SeedAsync(t, new() { At = midnight.AddDays(-1) }).ConfigureAwait(true);

        Assert.Equal([before, first], await this.PageAllAsync(t, new() { LastMessageFrom = midnight.AddDays(-1), LastMessageTo = midnight }).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePhoneFilter_IsAboutPeople_AndReturnsNoGroup(bool hasPhone)
    {
        Tenant t = await this.SeedTenantAsync("people").ConfigureAwait(true);
        Guid withNumber = await this.SeedAsync(t, new() { At = s_now, Phone = "0900000000" }).ConfigureAwait(true);
        Guid without = await this.SeedAsync(t, new() { At = s_now.AddMinutes(-1) }).ConfigureAwait(true);
        _ = await this.SeedAsync(t, new() { At = s_now, Phone = "0900000000", Group = true }).ConfigureAwait(true);
        _ = await this.SeedAsync(t, new() { At = s_now, Group = true }).ConfigureAwait(true);

        Assert.Equal([hasPhone ? withNumber : without], await this.PageAllAsync(t, new() { HasPhone = hasPhone }).ConfigureAwait(true));
    }

    [Fact]
    public async Task EveryFilter_AlsoHoldsWithNotAnswered()
    {
        Tenant t = await this.SeedTenantAsync("both").ConfigureAwait(true);
        Guid tag = await this.SeedTagAsync(t).ConfigureAwait(true);
        Guid wanted = await this.SeedAsync(t, new() { At = s_now, Waiting = s_now, Tags = [tag] }).ConfigureAwait(true);
        _ = await this.SeedAsync(t, new() { At = s_now, Waiting = s_now.AddHours(-1) }).ConfigureAwait(true);
        _ = await this.SeedAsync(t, new() { At = s_now, Tags = [tag] }).ConfigureAwait(true);

        Assert.Equal([wanted], await this.PageAllAsync(t, new() { NotAnswered = true, TagIds = [tag] }).ConfigureAwait(true));
    }

    [Fact]
    public async Task AMergedContact_CountsByItsSurvivor()
    {
        Tenant t = await this.SeedTenantAsync("merged").ConfigureAwait(true);
        Guid stage = await this.SeedStageAsync(t).ConfigureAwait(true);
        Guid survivor = await this.SeedAsync(t, new() { At = s_now.AddHours(-1), Phone = "0900000000", Stage = stage }).ConfigureAwait(true);
        Guid source = await this.SeedAsync(t, new() { At = s_now }).ConfigureAwait(true);

        _ = await new PostgresInboxQueryStore(_runtime!)
            .MergeContactsAsync(t.Id, new MemberId(t.Member), await this.ContactOfAsync(survivor).ConfigureAwait(true), [await this.ContactOfAsync(source).ConfigureAwait(true)], s_now)
            .ConfigureAwait(true);

        Assert.Equal([source, survivor], await this.PageAllAsync(t, new() { HasPhone = true }).ConfigureAwait(true));
        Assert.Empty(await this.PageAllAsync(t, new() { HasPhone = false }).ConfigureAwait(true));
        Assert.Equal([source, survivor], await this.PageAllAsync(t, new() { StageId = stage }).ConfigureAwait(true));
    }

    [Fact]
    public async Task Paging_GivesEveryConversationOnce_InOrder_ThroughEqualTimes_AndThoseWithoutAMessage()
    {
        Tenant t = await this.SeedTenantAsync("paging").ConfigureAwait(true);
        List<Guid> equal = [];
        List<Guid> silent = [];
        for (int i = 0; i < 3; i++)
        {
            equal.Add(await this.SeedAsync(t, new() { At = s_now, Waiting = s_now }).ConfigureAwait(true));
            silent.Add(await this.SeedAsync(t, new()).ConfigureAwait(true));
        }

        // Times a microsecond apart are two times.
        Guid justAfter = await this.SeedAsync(t, new() { At = s_now.AddTicks(10), Waiting = s_now.AddTicks(10) }).ConfigureAwait(true);
        Guid justBefore = await this.SeedAsync(t, new() { At = s_now.AddTicks(-10), Waiting = s_now.AddTicks(-10) }).ConfigureAwait(true);
        List<Guid> newest = [justAfter, .. equal.Order(), justBefore, .. silent.Order()];
        List<Guid> waiting = [justBefore, .. equal.Order(), justAfter];

        foreach (int size in new[] { 1, 2, 4, 50 })
        {
            Assert.Equal(newest, await this.PageAllAsync(t, new(), size).ConfigureAwait(true));
            Assert.Equal(waiting, await this.PageAllAsync(t, new() { NotAnswered = true }, size).ConfigureAwait(true));
        }

        InboxPage exact = await this.ListAsync(t, new(), null, newest.Count).ConfigureAwait(true);
        InboxPage oneShort = await this.ListAsync(t, new(), null, newest.Count - 1).ConfigureAwait(true);
        Assert.Equal(newest.Count, exact.Conversations.Count);
        Assert.Null(exact.Next);
        Assert.Equal((newest.Count - 1, silent.Order().ElementAt(1)), (oneShort.Conversations.Count, oneShort.Next!.ConversationId));
    }

    [Theory]
    [InlineData(All, true, true, true)]
    [InlineData(AssignedAndUnassigned, false, true, true)]
    [InlineData(AssignedOnly, false, true, false)]
    public async Task WithoutTheAssignNode_OnlyWhatTheVisibilityModeShows(int mode, bool seesOthers, bool seesOwn, bool seesNobodys)
    {
        Tenant t = await this.SeedTenantAsync("visible").ConfigureAwait(true);
        Guid agent = await this.SeedMemberAsync(t).ConfigureAwait(true);
        Guid account = await this.SeedAccountAsync(t, mode).ConfigureAwait(true);
        Seeded Row(Guid[] assignees, DateTimeOffset? at) => new() { Account = account, Assignees = assignees, At = at, Waiting = at, Inbound = 1 };
        Guid others = await this.SeedAsync(t, Row([t.Member], s_now)).ConfigureAwait(true);
        Guid own = await this.SeedAsync(t, Row([agent], s_now.AddMinutes(-1))).ConfigureAwait(true);
        Guid nobodys = await this.SeedAsync(t, Row([], s_now.AddMinutes(-2))).ConfigureAwait(true);
        // Without a message they are read by the other branch of the statement.
        Guid othersSilent = await this.SeedAsync(t, Row([t.Member], null)).ConfigureAwait(true);

        List<Guid> expected = [];
        if (seesOthers)
        {
            expected.Add(others);
        }

        if (seesOwn)
        {
            expected.Add(own);
        }

        if (seesNobodys)
        {
            expected.Add(nobodys);
        }

        List<Guid> waiting = [.. Enumerable.Reverse(expected)];
        if (seesOthers)
        {
            expected.Add(othersSilent);
        }

        Assert.Equal(expected, await this.PageAllAsync(t, new(), 2, agent, applyVisibility: true).ConfigureAwait(true));
        Assert.Equal(waiting, await this.PageAllAsync(t, new() { NotAnswered = true }, 2, agent, applyVisibility: true).ConfigureAwait(true));
        InboxCounts counts = await _store!.CountAsync(t.Id, new MemberId(agent), true, []).ConfigureAwait(true);
        Assert.Equal(waiting.Count, counts.NotAnswered);
        Assert.Equal((await this.PageAllAsync(t, new() { Unread = true }, 50, agent, applyVisibility: true).ConfigureAwait(true)).Count, counts.Unread);
        Assert.Equal((await this.PageAllAsync(t, new() { Unassigned = true }, 50, agent, applyVisibility: true).ConfigureAwait(true)).Count, counts.Unassigned);

        // Asking for another member's conversations gives what the caller may see of them, and nothing else.
        Assert.Equal(
            seesOthers ? [others, othersSilent] : Array.Empty<Guid>(),
            await this.PageAllAsync(t, new() { AssigneeMemberId = t.Member }, 50, agent, applyVisibility: true).ConfigureAwait(true));
        Assert.Equal(4, (await this.PageAllAsync(t, new(), 50, agent).ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task EveryStatement_StaysInsideItsOrganization()
    {
        Tenant mine = await this.SeedTenantAsync("mine").ConfigureAwait(true);
        Tenant theirs = await this.SeedTenantAsync("theirs").ConfigureAwait(true);
        Guid tag = await this.SeedTagAsync(mine).ConfigureAwait(true);
        Guid stage = await this.SeedStageAsync(mine).ConfigureAwait(true);
        Guid ours = await this.SeedAsync(mine, new() { At = s_now, ReadUpTo = 0 }).ConfigureAwait(true);
        Guid oursSilent = await this.SeedAsync(mine, new()).ConfigureAwait(true);

        // The other organization has rows with the same ids that would pass every filter.
        Guid contact = await this.ContactOfAsync(ours).ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO omni_tag (organization_id, id, name) VALUES ('{theirs.Id.Value}', '{tag}', 't')").ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO omni_deal_stage (organization_id, id, name, created_at, updated_at) VALUES ('{theirs.Id.Value}', '{stage}', 's', now(), now())").ConfigureAwait(true);
        _ = await this.SeedAsync(theirs, new() { Id = ours, Contact = contact, At = s_now, Waiting = s_now, Phone = "0900000000", Tags = [tag], Stage = stage, Inbound = 1, ManualUnread = true }).ConfigureAwait(true);
        _ = await this.SeedAsync(theirs, new() { Id = oursSilent, Inbound = 1 }).ConfigureAwait(true);
        _ = await this.SeedAsync(theirs, new()).ConfigureAwait(true);

        // As the superuser, which row-level security does not bind: each statement must filter by itself.
        PostgresInboxFilterStore unbound = new(_admin!);
        foreach (PostgresInboxFilterStore store in new[] { unbound, _store! })
        {
            async Task<Guid[]> Ids(InboxFilter filter)
                => [.. (await store.ListAsync(mine.Id, new MemberId(mine.Member), false, filter, null, 50).ConfigureAwait(false)).Conversations.Select(static c => c.Conversation.Id)];

            Assert.Equal([ours, oursSilent], await Ids(new()).ConfigureAwait(true));
            Assert.Empty(await Ids(new() { NotAnswered = true }).ConfigureAwait(true));
            Assert.Empty(await Ids(new() { Unread = true }).ConfigureAwait(true));
            Assert.Empty(await Ids(new() { HasPhone = true }).ConfigureAwait(true));
            Assert.Empty(await Ids(new() { TagIds = [tag] }).ConfigureAwait(true));
            Assert.Empty(await Ids(new() { StageId = stage }).ConfigureAwait(true));
            Assert.Equal(new InboxCounts(0, 0, 2), await store.CountAsync(mine.Id, new MemberId(mine.Member), false, []).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task EachCount_StopsAt100_InsideItsOrganization()
    {
        Tenant t = await this.SeedTenantAsync("capped").ConfigureAwait(true);
        Tenant other = await this.SeedTenantAsync("uncapped").ConfigureAwait(true);
        // Every row waits, is unread and is assigned to nobody.
        await this.SeedManyAsync(t, 99).ConfigureAwait(true);
        await this.SeedManyAsync(other, 5).ConfigureAwait(true);
        // As the superuser, which row-level security does not bind: each count must filter by organization itself.
        PostgresInboxFilterStore unbound = new(_admin!);
        Task<InboxCounts> Count() => unbound.CountAsync(t.Id, new MemberId(t.Member), false, []);
        Assert.Equal(new InboxCounts(99, 99, 99), await Count().ConfigureAwait(true));

        await this.SeedManyAsync(t, 1).ConfigureAwait(true);
        Assert.Equal(new InboxCounts(100, 100, 100), await Count().ConfigureAwait(true));

        await this.SeedManyAsync(t, 1).ConfigureAwait(true);
        Assert.Equal(new InboxCounts(100, 100, 100), await Count().ConfigureAwait(true));
    }

    private static string Sql(DateTimeOffset? time)
        => time is { } value ? $"'{value.ToString("yyyy-MM-dd HH:mm:ss.ffffffK", CultureInfo.InvariantCulture)}'" : "NULL";

    private Task<InboxPage> ListAsync(Tenant tenant, InboxFilter filter, InboxCursor? after, int size, Guid member = default, bool applyVisibility = false)
        => _store!.ListAsync(tenant.Id, new MemberId(member == Guid.Empty ? tenant.Member : member), applyVisibility, filter, after, size);

    private async Task<List<Guid>> PageAllAsync(Tenant tenant, InboxFilter filter, int size = 2, Guid member = default, bool applyVisibility = false)
    {
        List<Guid> ids = [];
        InboxCursor? after = null;
        for (int i = 0; i < 100; i++)
        {
            InboxPage page = await this.ListAsync(tenant, filter, after, size, member, applyVisibility).ConfigureAwait(false);
            ids.AddRange(page.Conversations.Select(static c => c.Conversation.Id));
            if (page.Next is null)
            {
                return ids;
            }

            after = page.Next;
        }

        throw new InvalidOperationException("The paging does not end.");
    }

    private Task<InboxCounts> CountAsync(Tenant tenant, bool applyVisibility = false, params Guid[] accounts)
        => _store!.CountAsync(tenant.Id, new MemberId(tenant.Member), applyVisibility, accounts);

    private async Task<Tenant> SeedTenantAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status, created_at) VALUES ('{organization.Value}', '{slug}', '{slug}', 1, now())").ConfigureAwait(false);
        Tenant tenant = new(organization, Guid.Empty, Guid.Empty);
        tenant = tenant with { Member = await this.SeedMemberAsync(tenant).ConfigureAwait(false) };
        return tenant with { Account = await this.SeedAccountAsync(tenant, All).ConfigureAwait(false) };
    }

    private async Task<Guid> SeedMemberAsync(Tenant tenant)
    {
        Guid member = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, created_at) VALUES ('{tenant.Id.Value}', '{member}', 'M', '{member:N}@inbox.vn', 0, 1, now())").ConfigureAwait(false);
        return member;
    }

    private async Task<Guid> SeedAccountAsync(Tenant tenant, int visibility)
    {
        Guid account = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES ('{tenant.Id.Value}', '{account}', 1, 'Kênh', 2, '{tenant.Member}')").ConfigureAwait(false);
        await this.ExecAsync($"INSERT INTO omni_routing_settings (organization_id, channel_account_id, visibility) VALUES ('{tenant.Id.Value}', '{account}', {visibility})").ConfigureAwait(false);
        return account;
    }

    private async Task<Guid> SeedTagAsync(Tenant tenant)
    {
        Guid tag = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO omni_tag (organization_id, id, name) VALUES ('{tenant.Id.Value}', '{tag}', '{tag:N}')").ConfigureAwait(false);
        return tag;
    }

    private async Task<Guid> SeedStageAsync(Tenant tenant)
    {
        Guid stage = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO omni_deal_stage (organization_id, id, name, created_at, updated_at) VALUES ('{tenant.Id.Value}', '{stage}', '{stage:N}', now(), now())").ConfigureAwait(false);
        return stage;
    }

    private async Task SeedManyAsync(Tenant tenant, int count)
    {
        for (int i = 0; i < count; i++)
        {
            _ = await this.SeedAsync(tenant, new() { At = s_now, Waiting = s_now, Inbound = 1 }).ConfigureAwait(false);
        }
    }

    // A contact with one conversation, and whatever the filters look at.
    private async Task<Guid> SeedAsync(Tenant tenant, Seeded seeded)
    {
        Guid organization = tenant.Id.Value;
        Guid id = seeded.Id ?? Guid.CreateVersion7();
        Guid contact = seeded.Contact ?? Guid.CreateVersion7();
        Guid account = seeded.Account ?? tenant.Account;
        string phone = seeded.Phone is null ? "NULL" : $"'{seeded.Phone}'";
        string assignees = string.Join(',', seeded.Assignees.Select(static a => $"'{a}'"));
        await this.ExecAsync($"INSERT INTO omni_contact (organization_id, id, display_name, phone) VALUES ('{organization}', '{contact}', 'Khách', {phone})").ConfigureAwait(false);
        await this.ExecAsync($"INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, last_message_at, waiting_since, kind, assignee_member_ids, last_seq) VALUES ('{organization}', '{id}', '{account}', '{contact}', 't{++_threads}', 1, {Sql(seeded.At)}, {Sql(seeded.Waiting)}, {(seeded.Group ? 1 : 0)}, ARRAY[{assignees}]::uuid[], {seeded.Inbound + seeded.Outbound})").ConfigureAwait(false);
        for (int seq = 1; seq <= seeded.Inbound + seeded.Outbound; seq++)
        {
            int direction = seq <= seeded.Inbound ? 1 : 2;
            await this.ExecAsync($"INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, delivery_state) VALUES ('{organization}', '{id}', {seq}, '{Guid.CreateVersion7()}', {direction}, 1)").ConfigureAwait(false);
        }

        if (seeded.ReadUpTo is { } upTo)
        {
            await this.ReadAsync(tenant, id, tenant.Member, upTo).ConfigureAwait(false);
        }

        if (seeded.ManualUnread)
        {
            await this.ExecAsync($"INSERT INTO omni_conversation_marker (organization_id, conversation_id, manual_unread) VALUES ('{organization}', '{id}', true)").ConfigureAwait(false);
        }

        foreach (Guid tag in seeded.Tags)
        {
            await this.ExecAsync($"INSERT INTO omni_conversation_tag (organization_id, conversation_id, tag_id) VALUES ('{organization}', '{id}', '{tag}')").ConfigureAwait(false);
        }

        if (seeded.Stage is { } stage)
        {
            await this.ExecAsync($"INSERT INTO omni_deal (organization_id, id, contact_id, stage_id, channel_account_id, opened_at, changed_at) VALUES ('{organization}', '{Guid.CreateVersion7()}', '{contact}', '{stage}', '{account}', now(), now())").ConfigureAwait(false);
        }

        return id;
    }

    private Task ReadAsync(Tenant tenant, Guid conversation, Guid member, long upTo)
        => this.ExecAsync($"INSERT INTO omni_conversation_read (organization_id, conversation_id, member_id, last_read_seq) VALUES ('{tenant.Id.Value}', '{conversation}', '{member}', {upTo})");

    private async Task<Guid> ContactOfAsync(Guid conversation)
    {
        using NpgsqlCommand command = _admin!.CreateCommand($"SELECT contact_id FROM omni_conversation WHERE id = '{conversation}' LIMIT 1");
        return (Guid)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private sealed record Tenant(OrganizationId Id, Guid Member, Guid Account);

    private sealed record Seeded
    {
        public Guid? Id { get; init; }

        public Guid? Contact { get; init; }

        public Guid? Account { get; init; }

        public DateTimeOffset? At { get; init; }

        public DateTimeOffset? Waiting { get; init; }

        public bool Group { get; init; }

        public string? Phone { get; init; }

        public Guid[] Assignees { get; init; } = [];

        public Guid[] Tags { get; init; } = [];

        public Guid? Stage { get; init; }

        public int Inbound { get; init; }

        public int Outbound { get; init; }

        public long? ReadUpTo { get; init; }

        public bool ManualUnread { get; init; }
    }
}
