// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Omnichannel.Routing;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class InboxQueryStoreIntegrationTests : IAsyncLifetime
{
    private static readonly MemberId s_m1 = MemberId.NewVersion7();
    private static readonly MemberId s_m2 = MemberId.NewVersion7();

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;
    private PostgresInboxQueryStore? _query;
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
        _query = new PostgresInboxQueryStore(_runtimeDataSource);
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
        OrganizationId orgB = await this.SeedOrgAsync("isolation-b").ConfigureAwait(true);
        Guid accountB = await this.NewAccountAsync(orgB).ConfigureAwait(true);
        Guid ownConversation = await this.ReceiveAsync(orgB, accountB, "tb", "ub", "Nguyễn B", "mb", "xin chào", At(0)).ConfigureAwait(true);

        Assert.Equal(ownConversation, Assert.Single(await _query!.GetRowsAsync(orgB, MemberId.Empty, [ownConversation, f.C1]).ConfigureAwait(true)).Conversation.Id);

        Guid contactA = (await _stores!.Conversations.GetConversationAsync(f.Org, f.C1).ConfigureAwait(true))!.ContactId;
        Assert.Null(await _query!.GetContactAsync(orgB, contactA).ConfigureAwait(true));
        Assert.Null(await _query.UpdateContactAsync(orgB, contactA, "Hijack", "0912345678", At(9)).ConfigureAwait(true));
        Assert.Empty(await _query.BulkMarkReadAsync(orgB, s_m2, [f.C1, f.C2, f.C3]).ConfigureAwait(true));
        Assert.Empty(await _query.GetRowsAsync(orgB, MemberId.Empty, [f.C1]).ConfigureAwait(true));

        ContactProfile untouched = (await _query.GetContactAsync(f.Org, contactA).ConfigureAwait(true))!;
        Assert.Equal("Nguyễn Văn An", untouched.DisplayName);
        Assert.Equal(string.Empty, untouched.Phone);
    }

    [Fact]
    public async Task PhoneDetection_OnlyCustomerInboundOnCreate_NeverOverwritesAgentPhone_NeverFromOwnMessages()
    {
        OrganizationId org = await this.SeedOrgAsync("phone").ConfigureAwait(true);
        Guid account = await this.NewAccountAsync(org).ConfigureAwait(true);

        // Customer message with a number: detected, phone_source = 1.
        Guid conversation = await this.ReceiveAsync(org, account, "t1", "u1", "Lan", "m1", "gọi em 0912 345 678 nhé", At(0)).ConfigureAwait(true);
        Guid contact = (await _stores!.Conversations.GetConversationAsync(org, conversation).ConfigureAwait(true))!.ContactId;
        ContactProfile detected = (await _query!.GetContactAsync(org, contact).ConfigureAwait(true))!;
        Assert.Equal("0912345678", detected.Phone);
        Assert.Equal(1, detected.PhoneSource);

        // A later detected number replaces a detected one.
        _ = await this.ReceiveAsync(org, account, "t1", "u1", "Lan", "m2", "đổi sang 0988111222", At(1)).ConfigureAwait(true);
        Assert.Equal("0988111222", (await _query.GetContactAsync(org, contact).ConfigureAwait(true))!.Phone);

        // The agent sets a phone: source 2 is never overwritten by detection.
        Assert.NotNull(await _query.UpdateContactAsync(org, contact, null, "+84 377 654 321", At(2)).ConfigureAwait(true));
        _ = await this.ReceiveAsync(org, account, "t1", "u1", "Lan", "m3", "số khác 0911222333", At(3)).ConfigureAwait(true);
        ContactProfile agent = (await _query.GetContactAsync(org, contact).ConfigureAwait(true))!;
        Assert.Equal("+84 377 654 321", agent.Phone);
        Assert.Equal(2, agent.PhoneSource);

        // Clearing the phone resets the source, so detection works again.
        Assert.NotNull(await _query.UpdateContactAsync(org, contact, null, null, At(4)).ConfigureAwait(true));
        ContactProfile cleared = (await _query.GetContactAsync(org, contact).ConfigureAwait(true))!;
        Assert.Equal(string.Empty, cleared.Phone);
        Assert.Equal(0, cleared.PhoneSource);
        _ = await this.ReceiveAsync(org, account, "t1", "u1", "Lan", "m4", "0933 444 555", At(5)).ConfigureAwait(true);
        Assert.Equal("0933444555", (await _query.GetContactAsync(org, contact).ConfigureAwait(true))!.Phone);

        // The shop's own messages (is_self) never feed detection: the hotline is not the customer's phone.
        Guid ownConversation = await this.ReceiveAsync(org, account, "t2", "u2", "Mai", "n1", "chào bạn", At(6)).ConfigureAwait(true);
        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(
            org,
            Inbound(account, "t2", "u2", "Mai", "n2", "hotline 0911 222 333 ạ", At(7)) with { IsSelf = true }).ConfigureAwait(true);
        Guid ownContact = (await _stores.Conversations.GetConversationAsync(org, ownConversation).ConfigureAwait(true))!.ContactId;
        ContactProfile own = (await _query.GetContactAsync(org, ownContact).ConfigureAwait(true))!;
        Assert.Equal(string.Empty, own.Phone);
        Assert.Equal(0, own.PhoneSource);

        // A replayed provider message has no derived effect, even if its body would now match.
        InboundMessageInput first = Inbound(account, "t3", "u3", "Hà", "r1", "không có số", At(8));
        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(org, first).ConfigureAwait(true);
        ApplyInboundResult replay = await _stores.InboundMessages.ApplyInboundMessageAsync(org, first with { Body = "0912345678" }).ConfigureAwait(true);
        Assert.False(replay.Created);
        Guid replayContact = (await _stores.Conversations.GetConversationAsync(org, replay.ConversationId).ConfigureAwait(true))!.ContactId;
        Assert.Equal(string.Empty, (await _query.GetContactAsync(org, replayContact).ConfigureAwait(true))!.Phone);
    }

    [Fact]
    public async Task ContactChanged_IsTrueOnlyWhenDetectionChangedThePhone_AndSummariesCarryHasPhone()
    {
        OrganizationId org = await this.SeedOrgAsync("contactchanged").ConfigureAwait(true);
        Guid account = await this.NewAccountAsync(org).ConfigureAwait(true);

        ApplyInboundResult none = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, Inbound(account, "t1", "u1", "Lan", "m1", "chào shop", At(0))).ConfigureAwait(true);
        Assert.False(none.ContactChanged);
        Assert.False((await _stores.Conversations.GetConversationSummaryAsync(org, MemberId.Empty, none.ConversationId).ConfigureAwait(true))!.HasPhone);

        ApplyInboundResult set = await _stores.InboundMessages.ApplyInboundMessageAsync(org, Inbound(account, "t1", "u1", "Lan", "m2", "gọi 0912 345 678", At(1))).ConfigureAwait(true);
        Assert.True(set.ContactChanged);
        ConversationSummary summary = (await _stores.Conversations.GetConversationSummaryAsync(org, MemberId.Empty, set.ConversationId).ConfigureAwait(true))!;
        Assert.True(summary.HasPhone);
        Assert.Contains(
            await _stores.Conversations.ListConversationsForMemberAsync(org, MemberId.Empty, 10, false).ConfigureAwait(true),
            r => r.Conversation.Id == set.ConversationId && r.HasPhone);

        ApplyInboundResult same = await _stores.InboundMessages.ApplyInboundMessageAsync(org, Inbound(account, "t1", "u1", "Lan", "m3", "vẫn 0912345678", At(2))).ConfigureAwait(true);
        Assert.False(same.ContactChanged);

        Guid contact = (await _stores.Conversations.GetConversationAsync(org, set.ConversationId).ConfigureAwait(true))!.ContactId;
        Assert.NotNull(await _query!.UpdateContactAsync(org, contact, null, "0377654321", At(3)).ConfigureAwait(true));
        ApplyInboundResult agentSet = await _stores.InboundMessages.ApplyInboundMessageAsync(org, Inbound(account, "t1", "u1", "Lan", "m4", "số khác 0911222333", At(4))).ConfigureAwait(true);
        Assert.False(agentSet.ContactChanged);

        ApplyInboundResult self = await _stores.InboundMessages.ApplyInboundMessageAsync(
            org,
            Inbound(account, "t2", "u2", "Mai", "n1", "hotline 0911 222 333", At(5)) with { IsSelf = true }).ConfigureAwait(true);
        Assert.False(self.ContactChanged);
    }

    [Fact]
    public async Task ContactName_OverrideWinsOverProviderName_ClearingRevertsToLatestProviderName()
    {
        OrganizationId org = await this.SeedOrgAsync("names").ConfigureAwait(true);
        Guid account = await this.NewAccountAsync(org).ConfigureAwait(true);
        Guid conversation = await this.ReceiveAsync(org, account, "t1", "u1", "Nguyễn Văn An", "m1", "xin chào", At(0)).ConfigureAwait(true);
        Guid contact = (await _stores!.Conversations.GetConversationAsync(org, conversation).ConfigureAwait(true))!.ContactId;

        ContactProfile edited = (await _query!.UpdateContactAsync(org, contact, "Anh An VIP", null, At(1)).ConfigureAwait(true))!;
        Assert.Equal("Anh An VIP", edited.DisplayName);
        Assert.Equal("Nguyễn Văn An", edited.ProviderDisplayName);

        // Provider data writes provider_display_name only.
        _ = await this.ReceiveAsync(org, account, "t1", "u1", "An Nguyen (Zalo)", "m2", "alo", At(2)).ConfigureAwait(true);
        ContactProfile afterProvider = (await _query.GetContactAsync(org, contact).ConfigureAwait(true))!;
        Assert.Equal("Anh An VIP", afterProvider.DisplayName);
        Assert.Equal("An Nguyen (Zalo)", afterProvider.ProviderDisplayName);
        Assert.Equal("Anh An VIP", (await _query.GetRowsAsync(org, MemberId.Empty, [conversation]).ConfigureAwait(true))[0].ContactDisplayName);

        ContactProfile cleared = (await _query.UpdateContactAsync(org, contact, null, null, At(3)).ConfigureAwait(true))!;
        Assert.Equal("An Nguyen (Zalo)", cleared.DisplayName);
        Assert.Equal("An Nguyen (Zalo)", (await _query.GetRowsAsync(org, MemberId.Empty, [conversation]).ConfigureAwait(true))[0].ContactDisplayName);
    }

    [Fact]
    public async Task Contact_FollowsMergedIntoAndListsIdentitiesAndConversations()
    {
        Fixture f = await this.SeedFixtureAsync("merge").ConfigureAwait(true);
        Guid stale = (await _stores!.Conversations.GetConversationAsync(f.Org, f.C1).ConfigureAwait(true))!.ContactId;
        Guid survivor = (await _stores.Conversations.GetConversationAsync(f.Org, f.C3).ConfigureAwait(true))!.ContactId;
        await this.ExecAsync($"UPDATE omni_contact SET merged_into_id = '{survivor}' WHERE organization_id = '{f.Org.Value}' AND id = '{stale}';").ConfigureAwait(true);

        ContactProfile viaStale = (await _query!.GetContactAsync(f.Org, stale).ConfigureAwait(true))!;
        Assert.Equal(survivor, viaStale.Id);
        Assert.Equal(f.C3, Assert.Single(viaStale.ConversationIds));
        ContactIdentity identity = Assert.Single(viaStale.Identities);
        Assert.Equal(f.AccountB, identity.ChannelAccountId);
        Assert.Equal(ChannelKind.ZaloPersonal, identity.Channel);

        ContactProfile? updated = await _query.UpdateContactAsync(f.Org, stale, "Đã gộp", null, At(9)).ConfigureAwait(true);
        Assert.Equal(survivor, updated!.Id);
        Assert.Equal("Đã gộp", (await _query.GetContactAsync(f.Org, survivor).ConfigureAwait(true))!.DisplayName);
        Assert.Null(await _query.GetContactAsync(f.Org, Guid.CreateVersion7()).ConfigureAwait(true));
    }

    [Fact]
    public async Task BulkMarkRead_AdvancesToHead_ReturnsOnlyChangedIds_AndIsIdempotent()
    {
        Fixture f = await this.SeedFixtureAsync("bulk").ConfigureAwait(true);

        IReadOnlyList<Guid> first = await _query!.BulkMarkReadAsync(f.Org, s_m2, [f.C1, f.C2, f.C5, Guid.CreateVersion7()]).ConfigureAwait(true);
        Assert.Equal(Set(f.C1, f.C2, f.C5), [.. first]);
        Assert.Empty(await _query.BulkMarkReadAsync(f.Org, s_m2, [f.C1, f.C2, f.C5]).ConfigureAwait(true));

        IReadOnlyList<ConversationSummary> rows = await _query.GetRowsAsync(f.Org, s_m2, [f.C1, f.C2, f.C3, f.C4, f.C5]).ConfigureAwait(true);
        Assert.Equal(Set(f.C3, f.C4), [.. rows.Where(static r => r.UnreadCount > 0).Select(static r => r.Conversation.Id)]);
    }

    [Fact]
    public async Task GetRows_EqualsGetConversationSummary_ForEveryField_WithAndWithoutRoutingSettings()
    {
        Fixture f = await this.SeedFixtureAsync("rowsparity").ConfigureAwait(true);
        Guid[] ids = [f.C1, f.C2, f.C3, f.C4, f.C5];
        _ = await _stores!.Conversations.MarkConversationReadAsync(f.Org, f.C3, s_m1, 1).ConfigureAwait(true);
        _ = await _stores.OutboundMessages.AppendInternalNoteAsync(f.Org, f.C1, Guid.CreateVersion7(), s_m1, "ghi chú nội bộ").ConfigureAwait(true);
        _ = await _routing!.SaveSettingsAsync(
            f.Org,
            new RoutingSettings { ChannelAccountId = f.AccountA, Visibility = VisibilityMode.AssignedOnly },
            [],
            false,
            s_m1).ConfigureAwait(true);

        foreach (MemberId member in new[] { MemberId.Empty, s_m1 })
        {
            IReadOnlyList<ConversationSummary> rows = await _query!.GetRowsAsync(f.Org, member, ids).ConfigureAwait(true);
            Assert.Equal(ids.Length, rows.Count);
            foreach (Guid id in ids)
            {
                ConversationSummary row = rows.Single(r => r.Conversation.Id == id);
                ConversationSummary single = (await _stores.Conversations.GetConversationSummaryAsync(f.Org, member, id).ConfigureAwait(true))!;
                AssertConversationEqual(single.Conversation, row.Conversation);
                Assert.Equal(single.ContactDisplayName, row.ContactDisplayName);
                Assert.Equal(single.ContactAvatarObjectId, row.ContactAvatarObjectId);
                Assert.Equal(single.LastReadSeq, row.LastReadSeq);
                Assert.Equal(single.UnreadCount, row.UnreadCount);
                Assert.Equal(single.LastMessagePreview, row.LastMessagePreview);
                Assert.Equal(single.HasPhone, row.HasPhone);
                Assert.Equal(single.LastOutboundAt, row.LastOutboundAt);
                Assert.Equal(single.TagIds, row.TagIds);
            }
        }

        OrganizationId other = await this.SeedOrgAsync("rowsparity-other").ConfigureAwait(true);
        Assert.Empty(await _query!.GetRowsAsync(other, MemberId.Empty, ids).ConfigureAwait(true));
        Assert.Empty(await _query.GetRowsAsync(f.Org, MemberId.Empty, [Guid.CreateVersion7()]).ConfigureAwait(true));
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
        Assert.Equal(e.EscalationCount, a.EscalationCount);
        Assert.Equal(e.CreatedAt, a.CreatedAt);
        Assert.Equal(e.UpdatedAt, a.UpdatedAt);
    }

    private static HashSet<Guid> Set(params Guid[] ids) => [.. ids];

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
        OrganizationId org = await this.SeedOrgAsync(slug).ConfigureAwait(false);
        Guid accountA = await this.NewAccountAsync(org).ConfigureAwait(false);
        Guid accountB = await this.NewAccountAsync(org).ConfigureAwait(false);

        Guid c1 = await this.ReceiveAsync(org, accountA, "t1", "u1", "Nguyễn Văn An", "m1", "xin chào shop", At(0)).ConfigureAwait(false);
        Guid c2 = await this.ReceiveAsync(org, accountA, "t2", "u2", "Trần Thị Bích", "m2", "mình cần tư vấn áo khoác", At(1)).ConfigureAwait(false);
        _ = await _stores!.InboundMessages.ApplyInboundMessageAsync(
            org,
            Inbound(accountA, "t2", "u2", "Trần Thị Bích", "m2-reply", "đã gửi hàng cho bạn", At(2)) with { IsSelf = true }).ConfigureAwait(false);
        Guid c3 = await this.ReceiveAsync(org, accountB, "t3", "u3", "Lê Hoàng Cường", "m3", "số của mình 0912 345 678", At(3)).ConfigureAwait(false);
        Guid c4 = await this.ReceiveAsync(org, accountB, "t4", "u4", "Phạm Dung", "m4", "đơn hàng DH1234 ở đâu", At(4)).ConfigureAwait(false);
        Guid c5 = await this.ReceiveAsync(org, accountA, "t5", "u5", "Hoàng Em", "m5", "ok", At(5)).ConfigureAwait(false);

        await this.ExecAsync($"UPDATE omni_conversation SET state = {(short)ConversationState.Pending} WHERE organization_id = '{org.Value}' AND id = '{c2}';").ConfigureAwait(false);
        Assert.True(await _stores.Conversations.SetConversationAssigneesAsync(org, c4, [s_m1.Value]).ConfigureAwait(false));
        _ = await _stores.Conversations.MarkConversationReadAsync(org, c5, s_m1, long.MaxValue).ConfigureAwait(false);

        Guid tagVip = (await _tags!.UpsertAsync(org, Guid.Empty, "VIP", 0xFFFF0000, s_m1, 200, At(0)).ConfigureAwait(false)).Tag!.Id;
        Guid tagNew = (await _tags.UpsertAsync(org, Guid.Empty, "Khách mới", 0xFF00FF00, s_m1, 200, At(0)).ConfigureAwait(false)).Tag!.Id;
        Assert.True(await _tags.SetConversationTagsAsync(org, c1, [tagVip, tagNew], s_m1, At(6)).ConfigureAwait(false));
        Assert.True(await _tags.SetConversationTagsAsync(org, c3, [tagVip], s_m1, At(6)).ConfigureAwait(false));

        return new Fixture(org, accountA, accountB, c1, c2, c3, c4, c5, tagVip, tagNew);
    }

    private async Task<Guid> NewAccountAsync(OrganizationId org)
    {
        ChannelAccountRecord account = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = org,
            Id = Guid.CreateVersion7(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return account.Id;
    }

    private async Task<Guid> ReceiveAsync(
        OrganizationId org,
        Guid account,
        string thread,
        string user,
        string name,
        string messageId,
        string body,
        DateTimeOffset at)
    {
        ApplyInboundResult result = await _stores!.InboundMessages
            .ApplyInboundMessageAsync(org, Inbound(account, thread, user, name, messageId, body, at))
            .ConfigureAwait(false);
        return result.ConversationId;
    }

    private async Task<OrganizationId> SeedOrgAsync(string slug)
    {
        OrganizationId org = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{org.Value}', '{slug}-{org.Value:N}', 'Org {slug}', 1);")
            .ConfigureAwait(false);
        return org;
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
        OrganizationId Org,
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
