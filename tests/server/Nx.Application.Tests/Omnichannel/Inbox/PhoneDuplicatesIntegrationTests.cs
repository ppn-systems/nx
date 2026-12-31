// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbox;

/// <summary>
/// The other contacts with the phone number of one contact, on PostgreSQL. The store runs as <c>nx_runtime</c>; the
/// organization predicates are also asked as a superuser, whom row-level security does not hold back.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PhoneDuplicatesIntegrationTests : IAsyncLifetime
{
    private const int All = 1;
    private const int AssignedAndUnassigned = 2;
    private const int AssignedOnly = 3;
    private const string Phone = "0900000001";

    private static readonly DateTimeOffset s_now = new(2026, 12, 29, 8, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private PostgresInboxQueryStore? _store;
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
        _store = new PostgresInboxQueryStore(_runtime);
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
    public async Task ANumberTypedByAnAgent_AndOneDetectedInAMessage_AreTheSameNumber()
    {
        Tenant tenant = await this.SeedTenantAsync("typed").ConfigureAwait(true);
        Guid typed = await this.SeedContactAsync(tenant, "Gõ tay", phone: null).ConfigureAwait(true);
        Guid detected = await this.SeedContactAsync(tenant, "Đọc từ tin", phone: null).ConfigureAwait(true);

        // The two writers of a phone number: the agent's editor, and detection in a customer's message.
        Assert.True(VietnamesePhoneDetector.TryNormalize("+84 900 000 001", out string fromAgent));
        _ = await _store!.UpdateContactAsync(tenant.Id, typed, null, fromAgent, s_now).ConfigureAwait(true);
        Assert.True(VietnamesePhoneDetector.TryDetect("số em là 84900.000.001 ạ", out string fromMessage));
        await this.ExecAsync($"UPDATE omni_contact SET phone = '{fromMessage}', phone_source = 1 WHERE id = '{detected}'").ConfigureAwait(true);

        PhoneDuplicate found = Assert.Single(await this.ListAsync(tenant, detected).ConfigureAwait(true));
        Assert.Equal((typed, "Gõ tay"), (found.ContactId, found.DisplayName));
        Assert.Equal(await this.ConversationOfAsync(typed).ConfigureAwait(true), found.ConversationId);
        Assert.Equal((tenant.Account, ChannelKind.ZaloPersonal), (found.ChannelAccountId, found.ChannelKind));
        Assert.Equal(detected, Assert.Single(await this.ListAsync(tenant, typed).ConfigureAwait(true)).ContactId);
    }

    [Fact]
    public async Task TheSameNumberInAnotherOrganization_IsNeverTold_AlsoWithoutRowLevelSecurity()
    {
        Tenant a = await this.SeedTenantAsync("organization-a").ConfigureAwait(true);
        Tenant b = await this.SeedTenantAsync("organization-b").ConfigureAwait(true);
        Guid ofA = await this.SeedContactAsync(a, "A một").ConfigureAwait(true);
        Guid otherOfA = await this.SeedContactAsync(a, "A hai").ConfigureAwait(true);
        Guid ofB = await this.SeedContactAsync(b, "B một").ConfigureAwait(true);
        Guid otherOfB = await this.SeedContactAsync(b, "B hai").ConfigureAwait(true);

        foreach (PostgresInboxQueryStore store in new[] { _store!, new PostgresInboxQueryStore(_admin!) })
        {
            Assert.Equal([otherOfA], await IdsAsync(store, a, ofA).ConfigureAwait(true));
            Assert.Equal([otherOfB], await IdsAsync(store, b, ofB).ConfigureAwait(true));
            Assert.Empty(await IdsAsync(store, a, ofB).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task AMember_IsToldOnlyOfContactsTheySee_WithTheNewestConversationTheySee()
    {
        Tenant tenant = await this.SeedTenantAsync("visible").ConfigureAwait(true);
        Guid agent = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid open = await this.SeedAccountAsync(tenant, All, ChannelKind.FacebookPage).ConfigureAwait(true);
        Guid shared = await this.SeedAccountAsync(tenant, AssignedAndUnassigned, ChannelKind.ZaloPersonal).ConfigureAwait(true);
        Guid own = await this.SeedAccountAsync(tenant, AssignedOnly, ChannelKind.ZaloPersonal).ConfigureAwait(true);

        Guid asked = await this.SeedContactAsync(tenant, "Đang mở", account: open).ConfigureAwait(true);
        Guid everyone = await this.SeedContactAsync(tenant, "Mọi người thấy", account: open, assignees: [tenant.Member], lastMessage: s_now.AddHours(-1)).ConfigureAwait(true);
        Guid unassigned = await this.SeedContactAsync(tenant, "Chưa ai nhận", account: shared, lastMessage: s_now.AddHours(-2)).ConfigureAwait(true);
        Guid sharedOfOther = await this.SeedContactAsync(tenant, "Người khác nhận", account: shared, assignees: [tenant.Member]).ConfigureAwait(true);
        Guid mine = await this.SeedContactAsync(tenant, "Của tôi", account: own, assignees: [agent], lastMessage: s_now.AddHours(-3)).ConfigureAwait(true);
        Guid ownUnassigned = await this.SeedContactAsync(tenant, "Chỉ người nhận", account: own).ConfigureAwait(true);
        // Its newest conversation is hidden from the agent; an older one is not.
        Guid several = await this.SeedContactAsync(tenant, "Hai hội thoại", account: own, assignees: [tenant.Member], lastMessage: s_now).ConfigureAwait(true);
        Guid seen = await this.SeedConversationAsync(tenant, several, open, [], s_now.AddHours(-4)).ConfigureAwait(true);

        IReadOnlyList<PhoneDuplicate> visible = await _store!.ListPhoneDuplicatesAsync(tenant.Id, new MemberId(agent), true, asked, 10).ConfigureAwait(true);

        Assert.Equal([everyone, unassigned, mine, several], visible.Select(static d => d.ContactId));
        Assert.Equal((seen, open, ChannelKind.FacebookPage), (visible[3].ConversationId, visible[3].ChannelAccountId, visible[3].ChannelKind));

        IReadOnlyList<PhoneDuplicate> all = await _store.ListPhoneDuplicatesAsync(tenant.Id, new MemberId(agent), false, asked, 10).ConfigureAwait(true);
        Assert.Equal(
            new HashSet<Guid> { everyone, unassigned, sharedOfOther, mine, ownUnassigned, several },
            [.. all.Select(static d => d.ContactId)]);
        Assert.Equal(all.Count, all.Count(d => d.ContactId != asked));
        Assert.NotEqual(seen, all.Single(d => d.ContactId == several).ConversationId);
    }

    [Fact]
    public async Task MergedErasedAndGroupContacts_AreLeftOut()
    {
        Tenant tenant = await this.SeedTenantAsync("left-out").ConfigureAwait(true);
        Guid asked = await this.SeedContactAsync(tenant, "Đang mở").ConfigureAwait(true);
        Guid stays = await this.SeedContactAsync(tenant, "Còn lại").ConfigureAwait(true);
        // A merge moves the conversations; one is left here so that the merged mark alone keeps it out.
        Guid merged = await this.SeedContactAsync(tenant, "Đã gộp").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET merged_into_id = '{stays}' WHERE id = '{merged}'").ConfigureAwait(true);
        // Erasure clears the number; it is left here so that the erased mark alone keeps it out.
        Guid erased = await this.SeedContactAsync(tenant, "Đã xoá").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET erased_at = now() WHERE id = '{erased}'").ConfigureAwait(true);
        Guid group = await this.SeedContactAsync(tenant, "Nhóm").ConfigureAwait(true);
        await this.MakeGroupAsync(group).ConfigureAwait(true);

        Assert.Equal([stays], await IdsAsync(_store!, tenant, asked).ConfigureAwait(true));
        Assert.Empty(await IdsAsync(_store!, tenant, group).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("1234567", false)]
    [InlineData("+12345678", true)]
    public async Task OnlyAFullPhoneNumber_IsCompared(string? phone, bool compared)
    {
        Tenant tenant = await this.SeedTenantAsync("short").ConfigureAwait(true);
        Guid asked = await this.SeedContactAsync(tenant, "Một", phone: phone).ConfigureAwait(true);
        Guid other = await this.SeedContactAsync(tenant, "Hai", phone: phone).ConfigureAwait(true);
        _ = await this.SeedContactAsync(tenant, "Số khác").ConfigureAwait(true);

        Assert.Equal(compared ? [other] : [], await IdsAsync(_store!, tenant, asked).ConfigureAwait(true));
    }

    [Fact]
    public async Task MoreThanTheLimit_AreCutToTheLatestConversations()
    {
        Tenant tenant = await this.SeedTenantAsync("many").ConfigureAwait(true);
        Guid asked = await this.SeedContactAsync(tenant, "Đang mở").ConfigureAwait(true);
        // Seeded oldest first, so that the order of the ids is not the order asked for.
        List<Guid> newestFirst = [];
        for (int i = 0; i < 12; i++)
        {
            newestFirst.Insert(0, await this.SeedContactAsync(tenant, "Trùng", lastMessage: s_now.AddMinutes(i)).ConfigureAwait(true));
        }

        Assert.Equal(newestFirst.Take(10), await IdsAsync(_store!, tenant, asked).ConfigureAwait(true));
    }

    private static async Task<Guid[]> IdsAsync(PostgresInboxQueryStore store, Tenant tenant, Guid contact)
        => [.. (await store.ListPhoneDuplicatesAsync(tenant.Id, new MemberId(tenant.Member), false, contact, 10).ConfigureAwait(false)).Select(static d => d.ContactId)];

    private Task<IReadOnlyList<PhoneDuplicate>> ListAsync(Tenant tenant, Guid contact)
        => _store!.ListPhoneDuplicatesAsync(tenant.Id, new MemberId(tenant.Member), false, contact, 10);

    private async Task<Tenant> SeedTenantAsync(string slug)
    {
        Guid organization = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status, created_at) VALUES ('{organization}', '{slug}', '{slug}', 1, now())").ConfigureAwait(false);
        Tenant tenant = new(new OrganizationId(organization), Guid.Empty, Guid.Empty);
        tenant = tenant with { Member = await this.SeedMemberAsync(tenant).ConfigureAwait(false) };
        return tenant with { Account = await this.SeedAccountAsync(tenant, All, ChannelKind.ZaloPersonal).ConfigureAwait(false) };
    }

    private async Task<Guid> SeedMemberAsync(Tenant tenant)
    {
        Guid member = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, created_at) VALUES ('{tenant.Id.Value}', '{member}', 'M', '{member:N}@duplicate.vn', 0, 1, now())").ConfigureAwait(false);
        return member;
    }

    private async Task<Guid> SeedAccountAsync(Tenant tenant, int visibility, ChannelKind kind)
    {
        Guid account = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES ('{tenant.Id.Value}', '{account}', {(int)kind}, 'Kênh', 2, '{tenant.Member}')").ConfigureAwait(false);
        await this.ExecAsync($"INSERT INTO omni_routing_settings (organization_id, channel_account_id, visibility) VALUES ('{tenant.Id.Value}', '{account}', {visibility})").ConfigureAwait(false);
        return account;
    }

    // A contact with one direct conversation.
    private async Task<Guid> SeedContactAsync(
        Tenant tenant,
        string name,
        string? phone = Phone,
        Guid? account = null,
        Guid[]? assignees = null,
        DateTimeOffset? lastMessage = null)
    {
        Guid contact = Guid.CreateVersion7();
        string number = phone is null ? "NULL" : $"'{phone}'";
        await this.ExecAsync($"INSERT INTO omni_contact (organization_id, id, display_name, phone) VALUES ('{tenant.Id.Value}', '{contact}', '{name}', {number})").ConfigureAwait(false);
        _ = await this.SeedConversationAsync(tenant, contact, account ?? tenant.Account, assignees ?? [], lastMessage ?? s_now.AddDays(-1)).ConfigureAwait(false);
        return contact;
    }

    private async Task<Guid> SeedConversationAsync(Tenant tenant, Guid contact, Guid account, Guid[] assignees, DateTimeOffset lastMessage)
    {
        Guid conversation = Guid.CreateVersion7();
        string members = string.Join(',', assignees.Select(static a => $"'{a}'"));
        string at = lastMessage.ToString("O", CultureInfo.InvariantCulture);
        await this.ExecAsync($"INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, last_message_at, assignee_member_ids) VALUES ('{tenant.Id.Value}', '{conversation}', '{account}', '{contact}', 't{++_threads}', 1, '{at}', ARRAY[{members}]::uuid[])").ConfigureAwait(false);
        return conversation;
    }

    private Task MakeGroupAsync(Guid contact)
        => this.ExecAsync($"UPDATE omni_conversation SET kind = {(int)ChannelConversationKind.Group} WHERE contact_id = '{contact}'");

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

    private sealed record Tenant(OrganizationId Id, Guid Member, Guid Account);
}
