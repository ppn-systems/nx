// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Tags;
using Nx.Domain.Omnichannel.Routing;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Infrastructure.Persistence.Omnichannel.Routing;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbox;

[Trait("Category", "Integration")]
public sealed class InboxStoreIntegrationTests : IAsyncLifetime
{
    private static readonly MemberId s_m1 = MemberId.NewVersion7();

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;
    private PostgresInboxStore? _query;
    private PostgresTagStore? _tags;
    private PostgresRoutingSettingsStore? _routing;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);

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

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
            MaxPoolSize = 100,
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _stores = new PostgresOmnichannelTestStores(_runtimeDataSource);
        _query = new PostgresInboxStore(_runtimeDataSource);
        _tags = new PostgresTagStore(_runtimeDataSource);
        _routing = new PostgresRoutingSettingsStore(_runtimeDataSource);
    }

    public async Task DisposeAsync()
    {
        if (_runtimeDataSource is not null)
        {
            await _runtimeDataSource.DisposeAsync().ConfigureAwait(false);
        }

        if (_adminDataSource is not null)
        {
            await _adminDataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task OrganizationB_SeesNothingOfOrganizationA()
    {
        Fixture f = await this.SeedFixtureAsync("isolation").ConfigureAwait(true);
        OrganizationId organizationB = await this.SeedOrganizationAsync("isolation-b").ConfigureAwait(true);
        Guid accountB = await this.NewAccountAsync(organizationB).ConfigureAwait(true);
        Guid ownConversation = await this.ReceiveAsync(organizationB, accountB, "tb", "ub", "Nguyễn B", "mb", "xin chào", At(0)).ConfigureAwait(true);

        Assert.Equal(ownConversation, Assert.Single(await _query!.ListConversationSummariesAsync(organizationB, MemberId.Empty, [ownConversation, f.C1]).ConfigureAwait(true)).Conversation.Id);

        Guid contactA = (await _stores!.Conversations.GetConversationAsync(f.Organization, f.C1).ConfigureAwait(true))!.ContactId;
        Assert.Null(await _query!.GetContactAsync(organizationB, contactA).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, (await _query.UpdateContactAsync(organizationB, contactA, "Hijack", "0912345678", At(9)).ConfigureAwait(true)).Status);
        Assert.Empty(await _query.ListConversationSummariesAsync(organizationB, MemberId.Empty, [f.C1]).ConfigureAwait(true));

        ContactProfile untouched = (await _query.GetContactAsync(f.Organization, contactA).ConfigureAwait(true))!;
        Assert.Equal("Nguyễn Văn An", untouched.DisplayName);
        Assert.Equal(string.Empty, untouched.Phone);
    }

    [Fact]
    public async Task PhoneDetection_OnlyCustomerInboundOnCreate_NeverOverwritesAgentPhone_NeverFromOwnMessages()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("phone").ConfigureAwait(true);
        Guid account = await this.NewAccountAsync(organization).ConfigureAwait(true);

        // Customer message with a number: detected, phone_source = 1.
        Guid conversation = await this.ReceiveAsync(organization, account, "t1", "u1", "Lan", "m1", "gọi em 0912 345 678 nhé", At(0)).ConfigureAwait(true);
        Guid contact = (await _stores!.Conversations.GetConversationAsync(organization, conversation).ConfigureAwait(true))!.ContactId;
        ContactProfile detected = (await _query!.GetContactAsync(organization, contact).ConfigureAwait(true))!;
        Assert.Equal("0912345678", detected.Phone);
        Assert.Equal(1, await this.PhoneSourceAsync(contact).ConfigureAwait(true));

        // A later detected number replaces a detected one.
        _ = await this.ReceiveAsync(organization, account, "t1", "u1", "Lan", "m2", "đổi sang 0988111222", At(1)).ConfigureAwait(true);
        Assert.Equal("0988111222", (await _query.GetContactAsync(organization, contact).ConfigureAwait(true))!.Phone);

        // The agent sets a phone: source 2 is never overwritten by detection.
        Assert.Equal(OpStatus.Ok, (await _query.UpdateContactAsync(organization, contact, null, "+84 377 654 321", At(2)).ConfigureAwait(true)).Status);
        _ = await this.ReceiveAsync(organization, account, "t1", "u1", "Lan", "m3", "số khác 0911222333", At(3)).ConfigureAwait(true);
        ContactProfile agent = (await _query.GetContactAsync(organization, contact).ConfigureAwait(true))!;
        Assert.Equal("+84 377 654 321", agent.Phone);
        Assert.Equal(2, await this.PhoneSourceAsync(contact).ConfigureAwait(true));

        // Clearing the phone resets the source, so detection works again.
        Assert.Equal(OpStatus.Ok, (await _query.UpdateContactAsync(organization, contact, null, null, At(4)).ConfigureAwait(true)).Status);
        ContactProfile cleared = (await _query.GetContactAsync(organization, contact).ConfigureAwait(true))!;
        Assert.Equal(string.Empty, cleared.Phone);
        Assert.Equal(0, await this.PhoneSourceAsync(contact).ConfigureAwait(true));
        _ = await this.ReceiveAsync(organization, account, "t1", "u1", "Lan", "m4", "0933 444 555", At(5)).ConfigureAwait(true);
        Assert.Equal("0933444555", (await _query.GetContactAsync(organization, contact).ConfigureAwait(true))!.Phone);

        // The shop's own messages (is_self) never feed detection: the hotline is not the customer's phone.
        Guid ownConversation = await this.ReceiveAsync(organization, account, "t2", "u2", "Mai", "n1", "chào bạn", At(6)).ConfigureAwait(true);
        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(
            organization,
            Inbound(account, "t2", "u2", "Mai", "n2", "hotline 0911 222 333 ạ", At(7)) with { IsSelf = true }).ConfigureAwait(true);
        Guid ownContact = (await _stores.Conversations.GetConversationAsync(organization, ownConversation).ConfigureAwait(true))!.ContactId;
        ContactProfile own = (await _query.GetContactAsync(organization, ownContact).ConfigureAwait(true))!;
        Assert.Equal(string.Empty, own.Phone);
        Assert.Equal(0, await this.PhoneSourceAsync(ownContact).ConfigureAwait(true));

        // A replayed provider message has no derived effect, even if its body would now match.
        InboundMessageInput first = Inbound(account, "t3", "u3", "Hà", "r1", "không có số", At(8));
        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, first).ConfigureAwait(true);
        ApplyInboundResult replay = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, first with { Body = "0912345678" }).ConfigureAwait(true);
        Assert.False(replay.Created);
        Guid replayContact = (await _stores.Conversations.GetConversationAsync(organization, replay.ConversationId).ConfigureAwait(true))!.ContactId;
        Assert.Equal(string.Empty, (await _query.GetContactAsync(organization, replayContact).ConfigureAwait(true))!.Phone);
    }

    [Fact]
    public async Task ContactChanged_IsTrueOnlyWhenDetectionChangedThePhone()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("contactchanged").ConfigureAwait(true);
        Guid account = await this.NewAccountAsync(organization).ConfigureAwait(true);

        ApplyInboundResult none = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, Inbound(account, "t1", "u1", "Lan", "m1", "chào shop", At(0))).ConfigureAwait(true);
        Assert.False(none.ContactChanged);

        ApplyInboundResult set = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, Inbound(account, "t1", "u1", "Lan", "m2", "gọi 0912 345 678", At(1))).ConfigureAwait(true);
        Assert.True(set.ContactChanged);

        ApplyInboundResult same = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, Inbound(account, "t1", "u1", "Lan", "m3", "vẫn 0912345678", At(2))).ConfigureAwait(true);
        Assert.False(same.ContactChanged);

        Guid contact = (await _stores.Conversations.GetConversationAsync(organization, set.ConversationId).ConfigureAwait(true))!.ContactId;
        Assert.Equal(OpStatus.Ok, (await _query!.UpdateContactAsync(organization, contact, null, "0377654321", At(3)).ConfigureAwait(true)).Status);
        ApplyInboundResult agentSet = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, Inbound(account, "t1", "u1", "Lan", "m4", "số khác 0911222333", At(4))).ConfigureAwait(true);
        Assert.False(agentSet.ContactChanged);

        ApplyInboundResult self = await _stores.InboundMessages.ApplyInboundMessageAsync(
            organization,
            Inbound(account, "t2", "u2", "Mai", "n1", "hotline 0911 222 333", At(5)) with { IsSelf = true }).ConfigureAwait(true);
        Assert.False(self.ContactChanged);
    }

    [Fact]
    public async Task ContactName_OverrideWinsOverProviderName_ClearingRevertsToLatestProviderName()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("names").ConfigureAwait(true);
        Guid account = await this.NewAccountAsync(organization).ConfigureAwait(true);
        Guid conversation = await this.ReceiveAsync(organization, account, "t1", "u1", "Nguyễn Văn An", "m1", "xin chào", At(0)).ConfigureAwait(true);
        Guid contact = (await _stores!.Conversations.GetConversationAsync(organization, conversation).ConfigureAwait(true))!.ContactId;

        ContactProfile edited = (await _query!.UpdateContactAsync(organization, contact, "Anh An VIP", null, At(1)).ConfigureAwait(true)).Contact!;
        Assert.Equal("Anh An VIP", edited.DisplayName);
        Assert.Equal("Nguyễn Văn An", await this.ProviderNameAsync(contact).ConfigureAwait(true));

        // Provider data writes provider_display_name only.
        _ = await this.ReceiveAsync(organization, account, "t1", "u1", "An Nguyen (Zalo)", "m2", "alo", At(2)).ConfigureAwait(true);
        ContactProfile afterProvider = (await _query.GetContactAsync(organization, contact).ConfigureAwait(true))!;
        Assert.Equal("Anh An VIP", afterProvider.DisplayName);
        Assert.Equal("An Nguyen (Zalo)", await this.ProviderNameAsync(contact).ConfigureAwait(true));
        Assert.Equal("Anh An VIP", (await _query.ListConversationSummariesAsync(organization, MemberId.Empty, [conversation]).ConfigureAwait(true))[0].ContactDisplayName);

        ContactProfile cleared = (await _query.UpdateContactAsync(organization, contact, null, null, At(3)).ConfigureAwait(true)).Contact!;
        Assert.Equal("An Nguyen (Zalo)", cleared.DisplayName);
        Assert.Equal("An Nguyen (Zalo)", (await _query.ListConversationSummariesAsync(organization, MemberId.Empty, [conversation]).ConfigureAwait(true))[0].ContactDisplayName);
    }

    [Fact]
    public async Task Contact_FollowsMergedIntoAndListsIdentitiesAndConversations()
    {
        Fixture f = await this.SeedFixtureAsync("merge").ConfigureAwait(true);
        Guid stale = (await _stores!.Conversations.GetConversationAsync(f.Organization, f.C1).ConfigureAwait(true))!.ContactId;
        Guid survivor = (await _stores.Conversations.GetConversationAsync(f.Organization, f.C3).ConfigureAwait(true))!.ContactId;
        await this.ExecAsync($"UPDATE omni_contact SET merged_into_id = '{survivor}' WHERE organization_id = '{f.Organization.Value}' AND id = '{stale}';").ConfigureAwait(true);

        ContactProfile viaStale = (await _query!.GetContactAsync(f.Organization, stale).ConfigureAwait(true))!;
        Assert.Equal(survivor, viaStale.Id);
        Assert.Equal(f.C3, Assert.Single(viaStale.ConversationIds));
        Assert.Equal(1, await this.CountAsync($"SELECT count(*) FROM omni_channel_identity AS i JOIN omni_channel_account AS a ON a.organization_id = i.organization_id AND a.id = i.channel_account_id WHERE i.organization_id = '{f.Organization.Value}' AND i.contact_id = '{survivor}' AND i.channel_account_id = '{f.AccountB}' AND a.channel_kind = {(short)ChannelKind.ZaloPersonal}").ConfigureAwait(true));

        Assert.Equal(OpStatus.Conflict, (await _query.UpdateContactAsync(f.Organization, stale, "Đã gộp", null, At(9)).ConfigureAwait(true)).Status);
        Assert.NotEqual("Đã gộp", (await _query.GetContactAsync(f.Organization, survivor).ConfigureAwait(true))!.DisplayName);
        Assert.Equal(OpStatus.Ok, (await _query.UpdateContactAsync(f.Organization, survivor, "Đã gộp", null, At(9)).ConfigureAwait(true)).Status);
        Assert.Equal("Đã gộp", (await _query.GetContactAsync(f.Organization, survivor).ConfigureAwait(true))!.DisplayName);
        Assert.Null(await _query.GetContactAsync(f.Organization, Guid.CreateVersion7()).ConfigureAwait(true));
    }

    [Fact]
    public async Task GetContact_ChainOfTwoMerges_ResolvesToRootWithOnlyTheRootsConversationsOrderedById()
    {
        Fixture f = await this.SeedFixtureAsync("mergechain").ConfigureAwait(true);
        Guid contactA = (await _stores!.Conversations.GetConversationAsync(f.Organization, f.C1).ConfigureAwait(true))!.ContactId;
        Guid contactB = (await _stores.Conversations.GetConversationAsync(f.Organization, f.C2).ConfigureAwait(true))!.ContactId;
        Guid contactC = (await _stores.Conversations.GetConversationAsync(f.Organization, f.C3).ConfigureAwait(true))!.ContactId;

        // Give the root a second conversation, then chain A -> B -> C.
        await this.ExecAsync($"UPDATE omni_conversation SET contact_id = '{contactC}' WHERE organization_id = '{f.Organization.Value}' AND id = '{f.C4}';").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET merged_into_id = '{contactB}' WHERE organization_id = '{f.Organization.Value}' AND id = '{contactA}';").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET merged_into_id = '{contactC}' WHERE organization_id = '{f.Organization.Value}' AND id = '{contactB}';").ConfigureAwait(true);

        ContactProfile root = (await _query!.GetContactAsync(f.Organization, contactC).ConfigureAwait(true))!;
        Guid[] expected = [.. new[] { f.C3, f.C4 }.OrderBy(id => id)];
        Assert.Equal(expected, root.ConversationIds);

        foreach (Guid start in new[] { contactA, contactB })
        {
            ContactProfile viaChain = (await _query.GetContactAsync(f.Organization, start).ConfigureAwait(true))!;
            Assert.Equal(contactC, viaChain.Id);
            Assert.Equal(expected, viaChain.ConversationIds);
            Assert.Equal(root.DisplayName, viaChain.DisplayName);
            Assert.Equal(root.Phone, viaChain.Phone);
        }
    }

    [Fact]
    public async Task GetContact_ContactWithoutConversations_ReturnsEmptyConversationIds()
    {
        Fixture f = await this.SeedFixtureAsync("noconv").ConfigureAwait(true);
        Guid emptied = (await _stores!.Conversations.GetConversationAsync(f.Organization, f.C5).ConfigureAwait(true))!.ContactId;
        Guid other = (await _stores.Conversations.GetConversationAsync(f.Organization, f.C1).ConfigureAwait(true))!.ContactId;
        await this.ExecAsync($"UPDATE omni_conversation SET contact_id = '{other}' WHERE organization_id = '{f.Organization.Value}' AND id = '{f.C5}';").ConfigureAwait(true);

        ContactProfile profile = (await _query!.GetContactAsync(f.Organization, emptied).ConfigureAwait(true))!;
        Assert.Equal(emptied, profile.Id);
        Assert.NotNull(profile.ConversationIds);
        Assert.Empty(profile.ConversationIds);

        OrganizationId foreign = await this.SeedOrganizationAsync("noconv-other").ConfigureAwait(true);
        Assert.Null(await _query.GetContactAsync(foreign, emptied).ConfigureAwait(true));
    }

    [Fact]
    public async Task List_CapsTheUnreadCountAtOneHundred_AndEventRowsCarryNoReadState()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("unread-cap").ConfigureAwait(true);
        Guid account = await this.NewAccountAsync(organization).ConfigureAwait(true);
        Guid conversation = Guid.Empty;
        for (int i = 0; i < 103; i++)
        {
            conversation = await this.ReceiveAsync(organization, account, "t1", "u1", "Lan", $"m{i}", "xin chào", At(i)).ConfigureAwait(true);
        }

        _ = await _stores!.Conversations.MarkConversationReadAsync(organization, conversation, s_m1, 1).ConfigureAwait(true);

        ConversationSummary listed = Assert.Single(await _stores.Conversations.ListConversationsForMemberAsync(organization, s_m1, 10).ConfigureAwait(true));
        ConversationSummary own = (await _stores.Conversations.GetConversationSummaryAsync(organization, s_m1, conversation).ConfigureAwait(true))!;
        ConversationSummary row = Assert.Single(await _query!.ListConversationSummariesAsync(organization, s_m1, [conversation]).ConfigureAwait(true));
        Assert.Equal((100, 100, 100), (listed.UnreadCount, own.UnreadCount, row.UnreadCount));
        Assert.Equal((1L, 1L, 1L), (listed.LastReadSeq, own.LastReadSeq, row.LastReadSeq));

        ConversationSummary single = (await _stores.Conversations.GetConversationSummaryAsync(organization, MemberId.Empty, conversation).ConfigureAwait(true))!;
        ConversationSummary batch = Assert.Single(await _query.ListConversationSummariesAsync(organization, MemberId.Empty, [conversation]).ConfigureAwait(true));
        foreach (ConversationSummary eventRow in new[] { single, batch })
        {
            Assert.Equal(0, eventRow.UnreadCount);
            Assert.Equal(0L, eventRow.LastReadSeq);
            Assert.Equal(103L, eventRow.Conversation.LastSeq);
            Assert.Equal("xin chào", eventRow.LastMessagePreview);
        }
    }

    [Fact]
    public async Task List_KeepsOrderAndVisibility_WhenThePageIsChosenFirst()
    {
        Fixture f = await this.SeedFixtureAsync("page-order").ConfigureAwait(true);

        // c1 and c2 tie on the time (the id breaks the tie), c3 has none (sorts last).
        await this.ExecAsync($"UPDATE omni_conversation SET last_message_at = '{At(1):O}' WHERE organization_id = '{f.Organization.Value}' AND id IN ('{f.C1}', '{f.C2}');").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET last_message_at = NULL WHERE organization_id = '{f.Organization.Value}' AND id = '{f.C3}';").ConfigureAwait(true);
        Guid[] tied = [f.C1, f.C2];
        Array.Sort(tied, static (a, b) => string.CompareOrdinal(a.ToString("D"), b.ToString("D")));

        IReadOnlyList<ConversationSummary> all = await _stores!.Conversations.ListConversationsForMemberAsync(f.Organization, s_m1, 10).ConfigureAwait(true);
        Assert.Equal([f.C5, f.C4, tied[0], tied[1], f.C3], all.Select(static r => r.Conversation.Id));
        Assert.Equal(all.Take(3).Select(static r => r.Conversation.Id), (await _stores.Conversations.ListConversationsForMemberAsync(f.Organization, s_m1, 3).ConfigureAwait(true)).Select(static r => r.Conversation.Id));

        // Account A becomes assigned-only: its conversations are hidden from s_m1 and must not use up the page.
        _ = await _routing!.SaveSettingsAsync(
            f.Organization,
            new RoutingSettings { ChannelAccountId = f.AccountA, Visibility = VisibilityMode.AssignedOnly },
            [],
            false,
            s_m1).ConfigureAwait(true);
        IReadOnlyList<ConversationSummary> visible = await _stores.Conversations.ListConversationsForMemberAsync(f.Organization, s_m1, 2, applyVisibility: true).ConfigureAwait(true);
        Assert.Equal([f.C4, f.C3], visible.Select(static r => r.Conversation.Id));
    }

    [Fact]
    public async Task List_ReadsThePageAlongTheInboxIndex_OnAFilledTable()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("explain").ConfigureAwait(true);
        Guid account = await this.NewAccountAsync(organization).ConfigureAwait(true);
        _ = await this.ReceiveAsync(organization, account, "t0", "u0", "Lan", "m0", "xin chào", At(0)).ConfigureAwait(true);
        await this.ExecAsync(
            $"""
            INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, last_message_at)
            SELECT c.organization_id, gen_random_uuid(), c.channel_account_id, c.contact_id, 'bulk-' || n, c.state, c.last_message_at - make_interval(secs => n)
            FROM omni_conversation AS c CROSS JOIN generate_series(1, 20000) AS n
            WHERE c.organization_id = '{organization.Value}';
            ANALYZE omni_conversation;
            """).ConfigureAwait(true);

        List<string> plan = [];
        NpgsqlConnection connection = await _runtimeDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (connection.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await connection.BeginTransactionAsync().ConfigureAwait(true);
            await using (transaction.ConfigureAwait(true))
            {
                using (NpgsqlCommand pin = new("SELECT set_config('nx.organization_id', $1, true);", connection, transaction))
                {
                    _ = pin.Parameters.AddWithValue(organization.Value.ToString("D"));
                    _ = await pin.ExecuteNonQueryAsync().ConfigureAwait(true);
                }

                using NpgsqlCommand explain = new("EXPLAIN (COSTS OFF) " + ConversationSql.ListConversationsForMember, connection, transaction);
                _ = explain.Parameters.AddWithValue(organization.Value);
                _ = explain.Parameters.AddWithValue(s_m1.Value);
                _ = explain.Parameters.AddWithValue(50);
                _ = explain.Parameters.AddWithValue(false);
                NpgsqlDataReader reader = await explain.ExecuteReaderAsync().ConfigureAwait(true);
                await using (reader.ConfigureAwait(true))
                {
                    while (await reader.ReadAsync().ConfigureAwait(true))
                    {
                        plan.Add(reader.GetString(0));
                    }
                }
            }
        }

        Assert.Contains(plan, static line => line.Contains("using ix_omni_conversation_inbox on omni_conversation", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, static line => line.Contains("Seq Scan on omni_conversation c", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GetRows_EqualsGetConversationSummary_ForEveryField_WithAndWithoutRoutingSettings()
    {
        Fixture f = await this.SeedFixtureAsync("rowsparity").ConfigureAwait(true);
        Guid[] ids = [f.C1, f.C2, f.C3, f.C4, f.C5];
        _ = await _stores!.Conversations.MarkConversationReadAsync(f.Organization, f.C3, s_m1, 1).ConfigureAwait(true);
        _ = await _stores.OutboundMessages.AppendInternalNoteAsync(f.Organization, f.C1, Guid.CreateVersion7(), s_m1, "ghi chú nội bộ").ConfigureAwait(true);
        _ = await _routing!.SaveSettingsAsync(
            f.Organization,
            new RoutingSettings { ChannelAccountId = f.AccountA, Visibility = VisibilityMode.AssignedOnly },
            [],
            false,
            s_m1).ConfigureAwait(true);

        foreach (MemberId member in new[] { MemberId.Empty, s_m1 })
        {
            IReadOnlyList<ConversationSummary> rows = await _query!.ListConversationSummariesAsync(f.Organization, member, ids).ConfigureAwait(true);
            Assert.Equal(ids.Length, rows.Count);
            foreach (Guid id in ids)
            {
                ConversationSummary row = rows.Single(r => r.Conversation.Id == id);
                ConversationSummary single = (await _stores.Conversations.GetConversationSummaryAsync(f.Organization, member, id).ConfigureAwait(true))!;
                AssertConversationEqual(single.Conversation, row.Conversation);
                Assert.Equal(single.ContactDisplayName, row.ContactDisplayName);
                Assert.Equal(single.ContactAvatarObjectId, row.ContactAvatarObjectId);
                Assert.Equal(single.LastReadSeq, row.LastReadSeq);
                Assert.Equal(single.UnreadCount, row.UnreadCount);
                Assert.Equal(single.LastMessagePreview, row.LastMessagePreview);
                Assert.Equal(single.TagIds, row.TagIds);
                Assert.Equal(single.ChannelKind, row.ChannelKind);
            }
        }

        OrganizationId other = await this.SeedOrganizationAsync("rowsparity-other").ConfigureAwait(true);
        Assert.Empty(await _query!.ListConversationSummariesAsync(other, MemberId.Empty, ids).ConfigureAwait(true));
        Assert.Empty(await _query.ListConversationSummariesAsync(f.Organization, MemberId.Empty, [Guid.CreateVersion7()]).ConfigureAwait(true));
    }

    [Fact]
    public async Task GetRows_AndGetConversationSummary_CarryTheKindOfTheConversationsChannelAccount()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("rowskind").ConfigureAwait(true);
        Guid zalo = await this.NewAccountAsync(organization).ConfigureAwait(true);
        Guid messenger = await this.NewAccountAsync(organization, ChannelKind.FacebookPage).ConfigureAwait(true);
        Guid zaloConversation = await this.ReceiveAsync(organization, zalo, "tz", "uz", "Lan Zalo", "mz", "xin chào", At(0)).ConfigureAwait(true);
        Guid messengerConversation = await this.ReceiveAsync(organization, messenger, "tm", "um", "Lan Messenger", "mm", "alo", At(1)).ConfigureAwait(true);

        IReadOnlyList<ConversationSummary> rows = await _query!.ListConversationSummariesAsync(organization, MemberId.Empty, [zaloConversation, messengerConversation]).ConfigureAwait(true);
        Assert.Equal(ChannelKind.ZaloPersonal, rows.Single(r => r.Conversation.Id == zaloConversation).ChannelKind);
        Assert.Equal(ChannelKind.FacebookPage, rows.Single(r => r.Conversation.Id == messengerConversation).ChannelKind);

        ConversationSummary zaloSummary = (await _stores!.Conversations.GetConversationSummaryAsync(organization, MemberId.Empty, zaloConversation).ConfigureAwait(true))!;
        ConversationSummary messengerSummary = (await _stores.Conversations.GetConversationSummaryAsync(organization, MemberId.Empty, messengerConversation).ConfigureAwait(true))!;
        Assert.Equal(ChannelKind.ZaloPersonal, zaloSummary.ChannelKind);
        Assert.Equal(ChannelKind.FacebookPage, messengerSummary.ChannelKind);
    }

    [Fact]
    public async Task MergeContacts_MovesIdentitiesAndConversations_TagsAndNotesFollowConversation()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("merge-move").ConfigureAwait(true);
        Guid zalo = await this.NewAccountAsync(organization).ConfigureAwait(true);
        Guid messenger = await this.NewAccountAsync(organization, ChannelKind.FacebookPage).ConfigureAwait(true);
        Guid zaloConversation = await this.ReceiveAsync(organization, zalo, "tz", "uz", "Lan Zalo", "mz", "xin chào", At(0)).ConfigureAwait(true);
        Guid messengerConversation = await this.ReceiveAsync(organization, messenger, "tm", "um", "Lan Messenger", "mm", "alo", At(1)).ConfigureAwait(true);
        Guid survivor = await this.ContactOfAsync(organization, zaloConversation).ConfigureAwait(true);
        Guid merged = await this.ContactOfAsync(organization, messengerConversation).ConfigureAwait(true);
        Guid tag = (await _tags!.UpsertAsync(organization, Guid.Empty, "VIP", 0xFFFF0000, s_m1, 200, At(0)).ConfigureAwait(true)).Tag!.Id;
        Assert.Equal(TagWriteStatus.Ok, (await _tags.SetConversationTagsAsync(organization, messengerConversation, [tag], s_m1, 50, At(2)).ConfigureAwait(true)).Status);
        _ = await _stores!.OutboundMessages.AppendInternalNoteAsync(organization, messengerConversation, Guid.CreateVersion7(), s_m1, "ghi chú nội bộ").ConfigureAwait(true);
        long tagRows = await this.CountAsync($"SELECT count(*) FROM omni_conversation_tag WHERE organization_id = '{organization.Value}'").ConfigureAwait(true);
        long messageRows = await this.CountAsync($"SELECT count(*) FROM omni_message WHERE organization_id = '{organization.Value}'").ConfigureAwait(true);

        MergeContactsOutcome outcome = await _query!.MergeContactsAsync(organization, s_m1, survivor, [merged], At(5)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(survivor, outcome.Survivor!.Id);
        Assert.Equal(messengerConversation, Assert.Single(outcome.MovedConversationIds));
        Assert.Equal(merged, Assert.Single(outcome.MergedContactIds));
        Assert.Equal(2, await this.CountAsync($"SELECT count(*) FROM omni_channel_identity WHERE organization_id = '{organization.Value}' AND contact_id = '{survivor}'").ConfigureAwait(true));
        Assert.Equal(0, await this.CountAsync($"SELECT count(*) FROM omni_channel_identity WHERE organization_id = '{organization.Value}' AND contact_id = '{merged}'").ConfigureAwait(true));
        Assert.Equal(2, await this.CountAsync($"SELECT count(*) FROM omni_conversation WHERE organization_id = '{organization.Value}' AND contact_id = '{survivor}'").ConfigureAwait(true));
        Assert.Equal(tagRows, await this.CountAsync($"SELECT count(*) FROM omni_conversation_tag WHERE organization_id = '{organization.Value}'").ConfigureAwait(true));
        Assert.Equal(messageRows, await this.CountAsync($"SELECT count(*) FROM omni_message WHERE organization_id = '{organization.Value}'").ConfigureAwait(true));
        Assert.Equal(1, await this.CountAsync($"SELECT count(*) FROM omni_conversation_tag WHERE organization_id = '{organization.Value}' AND conversation_id = '{messengerConversation}'").ConfigureAwait(true));
        Assert.Equal(survivor, await this.MergedIntoAsync(organization, merged).ConfigureAwait(true));
        Assert.Null(await this.MergedIntoAsync(organization, survivor).ConfigureAwait(true));
        Assert.Equal(survivor, (await _query.GetContactAsync(organization, merged).ConfigureAwait(true))!.Id);
        Assert.Equal(2, await this.CountAsync($"SELECT count(*) FROM omni_channel_identity WHERE organization_id = '{organization.Value}' AND contact_id = '{survivor}'").ConfigureAwait(true));
    }

    [Fact]
    public async Task MergeContacts_ZaloToZaloDuplicates_Merge()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("merge-zz").ConfigureAwait(true);
        Guid account = await this.NewAccountAsync(organization).ConfigureAwait(true);
        Guid c1 = await this.ReceiveAsync(organization, account, "t1", "u1", "Lan", "m1", "a", At(0)).ConfigureAwait(true);
        Guid c2 = await this.ReceiveAsync(organization, account, "t2", "u2", "Lan (mới)", "m2", "b", At(1)).ConfigureAwait(true);
        Guid a = await this.ContactOfAsync(organization, c1).ConfigureAwait(true);
        Guid b = await this.ContactOfAsync(organization, c2).ConfigureAwait(true);

        MergeContactsOutcome outcome = await _query!.MergeContactsAsync(organization, s_m1, a, [b], At(3)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        ContactProfile profile = (await _query.GetContactAsync(organization, b).ConfigureAwait(true))!;
        Assert.Equal(a, profile.Id);
        Assert.Equal(2, await this.CountAsync($"SELECT count(*) FROM omni_channel_identity WHERE organization_id = '{organization.Value}' AND contact_id = '{a}'").ConfigureAwait(true));
        Assert.Equal(new HashSet<Guid> { c1, c2 }, [.. profile.ConversationIds]);
    }

    [Fact]
    public async Task MergeContacts_ChainA_B_C_CollapsesToDepthOne()
    {
        (OrganizationId organization, Guid a, Guid b, Guid c) = await this.SeedThreeContactsAsync("merge-chain").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, (await _query!.MergeContactsAsync(organization, s_m1, b, [a], At(4)).ConfigureAwait(true)).Status);
        Assert.Equal(b, await this.MergedIntoAsync(organization, a).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, (await _query.MergeContactsAsync(organization, s_m1, c, [b], At(5)).ConfigureAwait(true)).Status);

        Assert.Equal(c, await this.MergedIntoAsync(organization, a).ConfigureAwait(true));
        Assert.Equal(c, await this.MergedIntoAsync(organization, b).ConfigureAwait(true));
        Assert.Null(await this.MergedIntoAsync(organization, c).ConfigureAwait(true));
        Assert.Equal(c, (await _query.GetContactAsync(organization, a).ConfigureAwait(true))!.Id);
    }

    [Fact]
    public async Task MergeContacts_TargetIsAlreadyMerged_ResolvesToRoot_NoCycle()
    {
        (OrganizationId organization, Guid a, Guid b, Guid c) = await this.SeedThreeContactsAsync("merge-root").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, (await _query!.MergeContactsAsync(organization, s_m1, b, [a], At(4)).ConfigureAwait(true)).Status);

        MergeContactsOutcome outcome = await _query.MergeContactsAsync(organization, s_m1, a, [c], At(5)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(b, outcome.Survivor!.Id);
        Assert.Equal(b, await this.MergedIntoAsync(organization, a).ConfigureAwait(true));
        Assert.Equal(b, await this.MergedIntoAsync(organization, c).ConfigureAwait(true));
        Assert.Null(await this.MergedIntoAsync(organization, b).ConfigureAwait(true));
    }

    [Fact]
    public async Task MergeContacts_SourceEqualsTarget_AfterResolution_IsInvalid()
    {
        (OrganizationId organization, Guid a, Guid b, _) = await this.SeedThreeContactsAsync("merge-same").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, (await _query!.MergeContactsAsync(organization, s_m1, b, [a], At(4)).ConfigureAwait(true)).Status);
        long logs = await this.CountAsync($"SELECT count(*) FROM omni_contact_merge_log WHERE organization_id = '{organization.Value}'").ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, (await _query.MergeContactsAsync(organization, s_m1, b, [a], At(5)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await _query.MergeContactsAsync(organization, s_m1, a, [b], At(5)).ConfigureAwait(true)).Status);

        Assert.Equal(logs, await this.CountAsync($"SELECT count(*) FROM omni_contact_merge_log WHERE organization_id = '{organization.Value}'").ConfigureAwait(true));
        Assert.Null(await this.MergedIntoAsync(organization, b).ConfigureAwait(true));
    }

    [Fact]
    public async Task MergeContacts_FillsSurvivorPhoneOnlyWhenEmpty_KeepsAgentName()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("merge-phone").ConfigureAwait(true);
        Guid account = await this.NewAccountAsync(organization).ConfigureAwait(true);
        Guid c1 = await this.ReceiveAsync(organization, account, "t1", "u1", "Lan", "m1", "chào", At(0)).ConfigureAwait(true);
        Guid c2 = await this.ReceiveAsync(organization, account, "t2", "u2", "Lan 2", "m2", "gọi em 0912 345 678 nhé", At(1)).ConfigureAwait(true);
        Guid c3 = await this.ReceiveAsync(organization, account, "t3", "u3", "Lan 3", "m3", "số 0988 111 222", At(2)).ConfigureAwait(true);
        Guid survivor = await this.ContactOfAsync(organization, c1).ConfigureAwait(true);
        Guid second = await this.ContactOfAsync(organization, c2).ConfigureAwait(true);
        Guid third = await this.ContactOfAsync(organization, c3).ConfigureAwait(true);
        _ = await _query!.UpdateContactAsync(organization, survivor, "Chị Lan VIP", null, At(3)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, (await _query.MergeContactsAsync(organization, s_m1, survivor, [second], At(4)).ConfigureAwait(true)).Status);
        ContactProfile filled = (await _query.GetContactAsync(organization, survivor).ConfigureAwait(true))!;
        Assert.Equal("0912345678", filled.Phone);
        Assert.Equal(1, await this.PhoneSourceAsync(survivor).ConfigureAwait(true));
        Assert.Equal("Chị Lan VIP", filled.DisplayName);

        Assert.Equal(OpStatus.Ok, (await _query.MergeContactsAsync(organization, s_m1, survivor, [third], At(5)).ConfigureAwait(true)).Status);
        ContactProfile kept = (await _query.GetContactAsync(organization, survivor).ConfigureAwait(true))!;
        Assert.Equal("0912345678", kept.Phone);
        Assert.Equal("Chị Lan VIP", kept.DisplayName);
    }

    [Fact]
    public async Task MergeContacts_ThreeSources_LogsOneRowPerSourceWithItsOwnIdentitiesAndConversations()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("merge-three").ConfigureAwait(true);
        Guid account = await this.NewAccountAsync(organization).ConfigureAwait(true);
        Guid cSurvivor = await this.ReceiveAsync(organization, account, "t0", "u0", "Gốc", "m0", "chào", At(0)).ConfigureAwait(true);
        Guid c1 = await this.ReceiveAsync(organization, account, "t1", "u1", "Nguồn 1", "m1", "chào", At(1)).ConfigureAwait(true);
        Guid c2 = await this.ReceiveAsync(organization, account, "t2", "u2", "Nguồn 2", "m2", "chào", At(2)).ConfigureAwait(true);
        Guid c3 = await this.ReceiveAsync(organization, account, "t3", "u3", "Nguồn 3", "m3", "chào", At(3)).ConfigureAwait(true);
        Guid cSpare = await this.ReceiveAsync(organization, account, "t4", "u4", "Dự phòng", "m4", "chào", At(4)).ConfigureAwait(true);
        Guid survivor = await this.ContactOfAsync(organization, cSurvivor).ConfigureAwait(true);
        Guid s1 = await this.ContactOfAsync(organization, c1).ConfigureAwait(true);
        Guid s2 = await this.ContactOfAsync(organization, c2).ConfigureAwait(true);
        Guid s3 = await this.ContactOfAsync(organization, c3).ConfigureAwait(true);
        Guid spare = await this.ContactOfAsync(organization, cSpare).ConfigureAwait(true);

        // Source 2 ends with two conversations; source 3 keeps its identity but loses its only conversation.
        await this.ExecAsync($"UPDATE omni_conversation SET contact_id = '{s2}' WHERE organization_id = '{organization.Value}' AND id = '{cSpare}';").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET contact_id = '{spare}' WHERE organization_id = '{organization.Value}' AND id = '{c3}';").ConfigureAwait(true);

        Guid[] identities1 = await this.IdentityIdsAsync(organization, s1).ConfigureAwait(true);
        Guid[] identities2 = await this.IdentityIdsAsync(organization, s2).ConfigureAwait(true);
        Guid[] identities3 = await this.IdentityIdsAsync(organization, s3).ConfigureAwait(true);
        _ = Assert.Single(identities1);
        _ = Assert.Single(identities3);

        MergeContactsOutcome outcome = await _query!.MergeContactsAsync(organization, s_m1, survivor, [s1, s2, s3], At(9)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.True(outcome.MovedConversationIds.ToHashSet().SetEquals([c1, c2, cSpare]));
        Assert.Equal(3, outcome.MovedConversationIds.Count);
        Assert.Equal(3, await this.CountAsync($"SELECT count(*) FROM omni_contact_merge_log WHERE organization_id = '{organization.Value}' AND survivor_id = '{survivor}' AND actor_member_id = '{s_m1.Value}'").ConfigureAwait(true));
        Assert.Equal(3, await this.CountAsync($"SELECT count(DISTINCT id) FROM omni_contact_merge_log WHERE organization_id = '{organization.Value}' AND survivor_id = '{survivor}'").ConfigureAwait(true));
        await this.AssertLogAsync(organization, survivor, s1, identities1, [c1]).ConfigureAwait(true);
        await this.AssertLogAsync(organization, survivor, s2, identities2, [c2, cSpare]).ConfigureAwait(true);
        await this.AssertLogAsync(organization, survivor, s3, identities3, []).ConfigureAwait(true);
        Assert.Equal(0, await this.CountAsync($"SELECT count(*) FROM omni_channel_identity WHERE organization_id = '{organization.Value}' AND contact_id IN ('{s1}', '{s2}', '{s3}')").ConfigureAwait(true));
        Assert.Equal(0, await this.CountAsync($"SELECT count(*) FROM omni_conversation WHERE organization_id = '{organization.Value}' AND contact_id IN ('{s1}', '{s2}', '{s3}')").ConfigureAwait(true));
        Assert.Equal(3, await this.CountAsync($"SELECT count(*) FROM omni_conversation WHERE organization_id = '{organization.Value}' AND contact_id = '{survivor}' AND id IN ('{c1}', '{c2}', '{cSpare}')").ConfigureAwait(true));

        // Isolation: a source contact that belongs to another organization is NotFound and nothing moves.
        OrganizationId other = await this.SeedOrganizationAsync("merge-three-other").ConfigureAwait(true);
        Guid otherAccount = await this.NewAccountAsync(other).ConfigureAwait(true);
        Guid foreign = await this.ContactOfAsync(other, await this.ReceiveAsync(other, otherAccount, "tf", "uf", "Ngoài", "mf", "chào", At(0)).ConfigureAwait(true)).ConfigureAwait(true);
        long logs = await this.CountAsync("SELECT count(*) FROM omni_contact_merge_log").ConfigureAwait(true);
        long identitiesBefore = await this.CountAsync($"SELECT count(*) FROM omni_channel_identity WHERE organization_id = '{other.Value}' AND contact_id = '{foreign}'").ConfigureAwait(true);

        MergeContactsOutcome rejected = await _query.MergeContactsAsync(organization, s_m1, survivor, [foreign], At(10)).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, rejected.Status);
        Assert.Empty(rejected.MovedConversationIds);
        Assert.Equal(logs, await this.CountAsync("SELECT count(*) FROM omni_contact_merge_log").ConfigureAwait(true));
        Assert.Equal(identitiesBefore, await this.CountAsync($"SELECT count(*) FROM omni_channel_identity WHERE organization_id = '{other.Value}' AND contact_id = '{foreign}'").ConfigureAwait(true));
    }

    [Fact]
    public async Task UpdateContact_ReturnsTheUpdatedProfileWithConversationIds()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("update-profile").ConfigureAwait(true);
        Guid account = await this.NewAccountAsync(organization).ConfigureAwait(true);
        Guid first = await this.ReceiveAsync(organization, account, "t1", "u1", "Lan", "m1", "chào", At(0)).ConfigureAwait(true);
        Guid second = await this.ReceiveAsync(organization, account, "t2", "u2", "Lan 2", "m2", "chào", At(1)).ConfigureAwait(true);
        Guid contact = await this.ContactOfAsync(organization, first).ConfigureAwait(true);
        Guid spare = await this.ContactOfAsync(organization, second).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET contact_id = '{contact}' WHERE organization_id = '{organization.Value}' AND id = '{second}';").ConfigureAwait(true);

        ContactProfile? profile = (await _query!.UpdateContactAsync(organization, contact, "Chị Lan", "0912345678", At(5)).ConfigureAwait(true)).Contact;

        Assert.NotNull(profile);
        Assert.Equal(contact, profile.Id);
        Assert.Equal("Chị Lan", profile.DisplayName);
        Assert.Equal("0912345678", profile.Phone);
        Assert.Equal(At(5).UtcDateTime, (DateTime)(await this.ScalarAsync($"SELECT updated_at FROM omni_contact WHERE id = '{contact}'").ConfigureAwait(true))!);
        Assert.Equal(await this.ConversationIdsOfAsync(organization, contact).ConfigureAwait(true), profile.ConversationIds.ToArray());
        Assert.Equal(2, profile.ConversationIds.Count);
        Assert.NotEqual(spare, profile.Id);

        // The plain read maps the same columns: each holds a value no other one has.
        ContactProfile read = (await _query.GetContactAsync(organization, contact).ConfigureAwait(true))!;
        Assert.Equal((contact, "Chị Lan", "0912345678"), (read.Id, read.DisplayName, read.Phone));
        Assert.Equal(profile.ConversationIds, read.ConversationIds);
    }

    [Fact]
    public async Task MergeContacts_WritesMergeLogAndAuditWithIdsOnly()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("merge-audit").ConfigureAwait(true);
        Guid account = await this.NewAccountAsync(organization).ConfigureAwait(true);
        Guid c1 = await this.ReceiveAsync(organization, account, "t1", "u1", "Nguyễn Thị Hương", "m1", "chào", At(0)).ConfigureAwait(true);
        Guid c2 = await this.ReceiveAsync(organization, account, "t2", "u2", "Trần Văn Bình", "m2", "số 0912 345 678", At(1)).ConfigureAwait(true);
        Guid survivor = await this.ContactOfAsync(organization, c1).ConfigureAwait(true);
        Guid merged = await this.ContactOfAsync(organization, c2).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, (await _query!.MergeContactsAsync(organization, s_m1, survivor, [merged], At(4)).ConfigureAwait(true)).Status);

        Assert.Equal(1, await this.CountAsync($"SELECT count(*) FROM omni_contact_merge_log WHERE organization_id = '{organization.Value}' AND survivor_id = '{survivor}' AND merged_id = '{merged}' AND actor_member_id = '{s_m1.Value}' AND cardinality(identity_ids) = 1 AND conversation_ids = ARRAY['{c2}']::uuid[]").ConfigureAwait(true));
        string detail = await this.TextAsync($"SELECT detail_json::text FROM audit_log WHERE organization_id = '{organization.Value}' AND action = {(short)Nx.Contracts.Identity.Audit.AuditAction.ContactsMerged}").ConfigureAwait(true);
        Assert.Contains(survivor.ToString("D"), detail, StringComparison.Ordinal);
        Assert.Contains(merged.ToString("D"), detail, StringComparison.Ordinal);
        Assert.Contains("\"conversationCount\": 1", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("Hương", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("Bình", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("0912", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("u2", detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MergeContacts_CrossOrganization_ReturnsNotFound_AndDoesNotChangeOrganizationB()
    {
        OrganizationId organizationA = await this.SeedOrganizationAsync("merge-xa").ConfigureAwait(true);
        OrganizationId organizationB = await this.SeedOrganizationAsync("merge-xb").ConfigureAwait(true);
        Guid accountA = await this.NewAccountAsync(organizationA).ConfigureAwait(true);
        Guid accountB = await this.NewAccountAsync(organizationB).ConfigureAwait(true);
        Guid a1 = await this.ContactOfAsync(organizationA, await this.ReceiveAsync(organizationA, accountA, "t1", "u1", "A1", "m1", "x", At(0)).ConfigureAwait(true)).ConfigureAwait(true);
        Guid a2 = await this.ContactOfAsync(organizationA, await this.ReceiveAsync(organizationA, accountA, "t2", "u2", "A2", "m2", "y", At(1)).ConfigureAwait(true)).ConfigureAwait(true);
        Guid b1 = await this.ContactOfAsync(organizationB, await this.ReceiveAsync(organizationB, accountB, "t1", "u1", "B1", "m1", "z", At(2)).ConfigureAwait(true)).ConfigureAwait(true);
        string before = await this.SnapshotAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, (await _query!.MergeContactsAsync(organizationA, s_m1, a1, [b1], At(5)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await _query.MergeContactsAsync(organizationA, s_m1, b1, [a1], At(5)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await _query.MergeContactsAsync(organizationA, s_m1, a1, [a2, b1], At(5)).ConfigureAwait(true)).Status);

        Assert.Equal(before, await this.SnapshotAsync().ConfigureAwait(true));
        Assert.Null(await this.MergedIntoAsync(organizationB, b1).ConfigureAwait(true));
        Assert.Null(await this.MergedIntoAsync(organizationA, a2).ConfigureAwait(true));
    }

    [Fact]
    public async Task MergeContacts_Concurrent_OppositeDirections_NoDeadlockNoCycle()
    {
        (OrganizationId organization, Guid a, Guid b, _) = await this.SeedThreeContactsAsync("merge-race").ConfigureAwait(true);

        Task<MergeContactsOutcome> forward = Task.Run(() => _query!.MergeContactsAsync(organization, s_m1, b, [a], At(5)));
        Task<MergeContactsOutcome> backward = Task.Run(() => _query!.MergeContactsAsync(organization, s_m1, a, [b], At(5)));
        MergeContactsOutcome[] results = await Task.WhenAll(forward, backward).ConfigureAwait(true);

        Assert.Contains(results, static r => r.Status == OpStatus.Ok);
        Assert.All(results, static r => Assert.True(r.Status is OpStatus.Ok or OpStatus.Invalid));
        Guid? mergedA = await this.MergedIntoAsync(organization, a).ConfigureAwait(true);
        Guid? mergedB = await this.MergedIntoAsync(organization, b).ConfigureAwait(true);
        Assert.True((mergedA == b && mergedB is null) || (mergedB == a && mergedA is null), "exactly one root, no cycle");
        Assert.Equal(1, await this.CountAsync($"SELECT count(*) FROM omni_contact_merge_log WHERE organization_id = '{organization.Value}'").ConfigureAwait(true));
    }

    [Fact]
    public async Task MergeContacts_NonRootSource_ResolvesToItsRoot_AndRepointsIt()
    {
        (OrganizationId organization, Guid x, Guid r, Guid s) = await this.SeedThreeContactsAsync("merge-nonroot").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, (await _query!.MergeContactsAsync(organization, s_m1, r, [x], At(4)).ConfigureAwait(true)).Status);

        MergeContactsOutcome outcome = await _query.MergeContactsAsync(organization, s_m1, s, [x], At(5)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(r, Assert.Single(outcome.MergedContactIds));
        Assert.Equal(s, await this.MergedIntoAsync(organization, r).ConfigureAwait(true));
        Assert.Equal(s, await this.MergedIntoAsync(organization, x).ConfigureAwait(true));
        Assert.Null(await this.MergedIntoAsync(organization, s).ConfigureAwait(true));
    }

    [Fact]
    public async Task MergeContacts_Concurrent_ChainedDirections_NoDeadlockNoCycle()
    {
        (OrganizationId organization, Guid x, Guid r, Guid s) = await this.SeedThreeContactsAsync("merge-race2").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, (await _query!.MergeContactsAsync(organization, s_m1, r, [x], At(4)).ConfigureAwait(true)).Status);

        Task<MergeContactsOutcome> first = Task.Run(() => _query.MergeContactsAsync(organization, s_m1, r, [s], At(5)));
        Task<MergeContactsOutcome> second = Task.Run(() => _query.MergeContactsAsync(organization, s_m1, s, [x], At(5)));
        MergeContactsOutcome[] results = await Task.WhenAll(first, second).ConfigureAwait(true);
        Assert.All(results, static r => Assert.True(r.Status is OpStatus.Ok or OpStatus.Invalid or OpStatus.Conflict));
        Assert.Contains(results, static r => r.Status == OpStatus.Ok);

        // Every contact reaches one root in at most one hop; there is exactly one root.
        Guid? mx = await this.MergedIntoAsync(organization, x).ConfigureAwait(true);
        Guid? mr = await this.MergedIntoAsync(organization, r).ConfigureAwait(true);
        Guid? ms = await this.MergedIntoAsync(organization, s).ConfigureAwait(true);
        Guid[] roots = [.. new[] { (x, mx), (r, mr), (s, ms) }.Where(static p => p.Item2 is null).Select(static p => p.Item1)];
        _ = Assert.Single(roots);
        Assert.All(new[] { mx, mr, ms }.Where(static m => m is not null), m => Assert.Equal(roots[0], m));
    }

    [Fact]
    public async Task MergeContacts_InboundAfterMerge_LandsOnSurvivor()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("merge-inbound").ConfigureAwait(true);
        Guid zalo = await this.NewAccountAsync(organization).ConfigureAwait(true);
        Guid messenger = await this.NewAccountAsync(organization, ChannelKind.FacebookPage).ConfigureAwait(true);
        Guid c1 = await this.ReceiveAsync(organization, zalo, "tz", "uz", "Lan Zalo", "mz", "xin chào", At(0)).ConfigureAwait(true);
        Guid c2 = await this.ReceiveAsync(organization, messenger, "tm", "um", "Lan Messenger", "mm", "alo", At(1)).ConfigureAwait(true);
        Guid survivor = await this.ContactOfAsync(organization, c1).ConfigureAwait(true);
        Guid merged = await this.ContactOfAsync(organization, c2).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, (await _query!.MergeContactsAsync(organization, s_m1, survivor, [merged], At(3)).ConfigureAwait(true)).Status);

        Guid again = await this.ReceiveAsync(organization, messenger, "tm", "um", "Lan Messenger", "mm-2", "còn đó không", At(4)).ConfigureAwait(true);

        Assert.Equal(c2, again);
        Assert.Equal(survivor, await this.ContactOfAsync(organization, again).ConfigureAwait(true));
        Assert.Equal(survivor, (await _query.GetContactAsync(organization, merged).ConfigureAwait(true))!.Id);
        Assert.Null(await this.MergedIntoAsync(organization, survivor).ConfigureAwait(true));
    }

    private async Task<(OrganizationId Organization, Guid A, Guid B, Guid C)> SeedThreeContactsAsync(string slug)
    {
        OrganizationId organization = await this.SeedOrganizationAsync(slug).ConfigureAwait(false);
        Guid account = await this.NewAccountAsync(organization).ConfigureAwait(false);
        Guid a = await this.ContactOfAsync(organization, await this.ReceiveAsync(organization, account, "t1", "u1", "A", "m1", "x", At(0)).ConfigureAwait(false)).ConfigureAwait(false);
        Guid b = await this.ContactOfAsync(organization, await this.ReceiveAsync(organization, account, "t2", "u2", "B", "m2", "y", At(1)).ConfigureAwait(false)).ConfigureAwait(false);
        Guid c = await this.ContactOfAsync(organization, await this.ReceiveAsync(organization, account, "t3", "u3", "C", "m3", "z", At(2)).ConfigureAwait(false)).ConfigureAwait(false);
        return (organization, a, b, c);
    }

    private async Task<Guid[]> IdentityIdsAsync(OrganizationId organization, Guid contact)
        => (Guid[])(await this.ScalarAsync($"SELECT COALESCE(array_agg(id), ARRAY[]::uuid[]) FROM omni_channel_identity WHERE organization_id = '{organization.Value}' AND contact_id = '{contact}'").ConfigureAwait(false))!;

    private async Task<Guid[]> ConversationIdsOfAsync(OrganizationId organization, Guid contact)
        => (Guid[])(await this.ScalarAsync($"SELECT COALESCE(array_agg(id ORDER BY id), ARRAY[]::uuid[]) FROM omni_conversation WHERE organization_id = '{organization.Value}' AND contact_id = '{contact}'").ConfigureAwait(false))!;

    private async Task AssertLogAsync(OrganizationId organization, Guid survivor, Guid merged, Guid[] identities, Guid[] conversations)
    {
        string identityArray = ArrayLiteral(identities);
        string conversationArray = ArrayLiteral(conversations);
        Assert.Equal(1, await this.CountAsync(
            $"SELECT count(*) FROM omni_contact_merge_log WHERE organization_id = '{organization.Value}' AND survivor_id = '{survivor}' AND merged_id = '{merged}' AND actor_member_id = '{s_m1.Value}' "
            + $"AND identity_ids @> {identityArray} AND identity_ids <@ {identityArray} AND cardinality(identity_ids) = {identities.Length} "
            + $"AND conversation_ids @> {conversationArray} AND conversation_ids <@ {conversationArray} AND cardinality(conversation_ids) = {conversations.Length}").ConfigureAwait(false));
    }

    private static string ArrayLiteral(Guid[] ids)
        => ids.Length == 0 ? "ARRAY[]::uuid[]" : $"ARRAY[{string.Join(',', ids.Select(static id => $"'{id}'"))}]::uuid[]";

    private async Task<Guid> ContactOfAsync(OrganizationId organization, Guid conversation)
        => (await _stores!.Conversations.GetConversationAsync(organization, conversation).ConfigureAwait(false))!.ContactId;

    private async Task<Guid?> MergedIntoAsync(OrganizationId organization, Guid contact)
    {
        object? value = await this.ScalarAsync($"SELECT merged_into_id FROM omni_contact WHERE organization_id = '{organization.Value}' AND id = '{contact}'").ConfigureAwait(false);
        return value is Guid id ? id : null;
    }

    private async Task<short> PhoneSourceAsync(Guid contact)
        => (short)(await this.ScalarAsync($"SELECT phone_source FROM omni_contact WHERE id = '{contact}'").ConfigureAwait(false))!;

    private Task<string> ProviderNameAsync(Guid contact)
        => this.TextAsync($"SELECT provider_display_name FROM omni_contact WHERE id = '{contact}'");

    private async Task<long> CountAsync(string sql) => (long)(await this.ScalarAsync(sql).ConfigureAwait(false))!;

    private async Task<string> TextAsync(string sql) => (string)(await this.ScalarAsync(sql).ConfigureAwait(false))!;

    private Task<string> SnapshotAsync()
        => this.TextAsync(
            """
            SELECT
              (SELECT coalesce(string_agg(id::text || coalesce(merged_into_id::text, '-') || phone_source::text, ',' ORDER BY id), '') FROM omni_contact)
              || '|' ||
              (SELECT coalesce(string_agg(id::text || contact_id::text, ',' ORDER BY id), '') FROM omni_channel_identity)
              || '|' ||
              (SELECT coalesce(string_agg(id::text || contact_id::text, ',' ORDER BY id), '') FROM omni_conversation)
              || '|' ||
              (SELECT count(*)::text FROM omni_contact_merge_log)
            """);

    private async Task<object?> ScalarAsync(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            object? value = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            return value is DBNull ? null : value;
        }
    }

    private static void AssertConversationEqual(ConversationRecord e, ConversationRecord a)
    {
        Assert.Equal(e.OrganizationId, a.OrganizationId);
        Assert.Equal(e.Id, a.Id);
        Assert.Equal(e.ChannelAccountId, a.ChannelAccountId);
        Assert.Equal(e.ContactId, a.ContactId);
        Assert.Equal(e.ProviderThreadId, a.ProviderThreadId);
        Assert.Equal(e.State, a.State);
        Assert.Equal(e.LastSeq, a.LastSeq);
        Assert.Equal(e.LastMessageAt, a.LastMessageAt);
        Assert.Equal(e.LastInboundAt, a.LastInboundAt);
        Assert.Equal(e.AssigneeMemberIds, a.AssigneeMemberIds);
        Assert.Equal(e.WaitingSince, a.WaitingSince);
        Assert.Equal(e.PreviousAssigneeMemberIds, a.PreviousAssigneeMemberIds);
        Assert.Equal(e.CreatedAt, a.CreatedAt);
        Assert.Equal(e.UpdatedAt, a.UpdatedAt);
    }

    private static DateTimeOffset At(int minutes) => new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero).AddMinutes(minutes);

    private static InboundMessageInput Inbound(Guid account, string thread, string user, string name, string messageId, string body, DateTimeOffset at)
        => new()
        {
            ChannelAccountId = account,
            ProviderThreadId = thread,
            ProviderUserId = user,
            DisplayName = name,
            ProviderMessageId = messageId,
            Body = body,
            SentAt = at,
        };

    private async Task<Fixture> SeedFixtureAsync(string slug)
    {
        OrganizationId organization = await this.SeedOrganizationAsync(slug).ConfigureAwait(false);
        Guid accountA = await this.NewAccountAsync(organization).ConfigureAwait(false);
        Guid accountB = await this.NewAccountAsync(organization).ConfigureAwait(false);

        Guid c1 = await this.ReceiveAsync(organization, accountA, "t1", "u1", "Nguyễn Văn An", "m1", "xin chào shop", At(0)).ConfigureAwait(false);
        Guid c2 = await this.ReceiveAsync(organization, accountA, "t2", "u2", "Trần Thị Bích", "m2", "mình cần tư vấn áo khoác", At(1)).ConfigureAwait(false);
        _ = await _stores!.InboundMessages.ApplyInboundMessageAsync(
            organization,
            Inbound(accountA, "t2", "u2", "Trần Thị Bích", "m2-reply", "đã gửi hàng cho bạn", At(2)) with { IsSelf = true }).ConfigureAwait(false);
        Guid c3 = await this.ReceiveAsync(organization, accountB, "t3", "u3", "Lê Hoàng Cường", "m3", "số của mình 0912 345 678", At(3)).ConfigureAwait(false);
        Guid c4 = await this.ReceiveAsync(organization, accountB, "t4", "u4", "Phạm Dung", "m4", "đơn hàng DH1234 ở đâu", At(4)).ConfigureAwait(false);
        Guid c5 = await this.ReceiveAsync(organization, accountA, "t5", "u5", "Hoàng Em", "m5", "ok", At(5)).ConfigureAwait(false);

        await this.ExecAsync($"UPDATE omni_conversation SET state = {(short)ConversationState.Pending} WHERE organization_id = '{organization.Value}' AND id = '{c2}';").ConfigureAwait(false);
        Assert.NotNull(await _stores.Conversations.SetConversationAssigneesAsync(organization, c4, [s_m1.Value], MemberId.NewVersion7()).ConfigureAwait(false));
        _ = await _stores.Conversations.MarkConversationReadAsync(organization, c5, s_m1, long.MaxValue).ConfigureAwait(false);

        Guid tagVip = (await _tags!.UpsertAsync(organization, Guid.Empty, "VIP", 0xFFFF0000, s_m1, 200, At(0)).ConfigureAwait(false)).Tag!.Id;
        Guid tagNew = (await _tags.UpsertAsync(organization, Guid.Empty, "Khách mới", 0xFF00FF00, s_m1, 200, At(0)).ConfigureAwait(false)).Tag!.Id;
        Assert.Equal(TagWriteStatus.Ok, (await _tags.SetConversationTagsAsync(organization, c1, [tagVip, tagNew], s_m1, 50, At(6)).ConfigureAwait(false)).Status);
        Assert.Equal(TagWriteStatus.Ok, (await _tags.SetConversationTagsAsync(organization, c3, [tagVip], s_m1, 50, At(6)).ConfigureAwait(false)).Status);

        return new Fixture(organization, accountA, accountB, c1, c2, c3, c4, c5, tagVip, tagNew);
    }

    private async Task<Guid> NewAccountAsync(OrganizationId organization, ChannelKind kind = ChannelKind.ZaloPersonal)
    {
        ChannelAccountRecord account = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            Kind = kind,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return account.Id;
    }

    private async Task<Guid> ReceiveAsync(
        OrganizationId organization,
        Guid account,
        string thread,
        string user,
        string name,
        string messageId,
        string body,
        DateTimeOffset at)
    {
        ApplyInboundResult result = await _stores!.InboundMessages
            .ApplyInboundMessageAsync(organization, Inbound(account, thread, user, name, messageId, body, at))
            .ConfigureAwait(false);
        return result.ConversationId;
    }

    private async Task<OrganizationId> SeedOrganizationAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);")
            .ConfigureAwait(false);
        return organization;
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private sealed record Fixture(
        OrganizationId Organization,
        Guid AccountA,
        Guid AccountB,
        Guid C1,
        Guid C2,
        Guid C3,
        Guid C4,
        Guid C5,
        Guid TagVip,
        Guid TagNew);
}
