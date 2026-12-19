// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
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
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class InboxQueryStoreIntegrationTests : IAsyncLifetime
{
    private static readonly MemberId s_m1 = MemberId.NewVersion7();
    private static readonly MemberId s_m2 = MemberId.NewVersion7();

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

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
    public async Task Migration0007_AppliesTwice_Idempotent_AndKeepsForcedRls()
    {
        string sql = ReadMigration0007();
        for (int i = 0; i < 2; i++)
        {
            await this.ExecAsync(sql).ConfigureAwait(true);
        }

        foreach (string table in new[] { "omni_contact", "omni_message", "omni_conversation" })
        {
            Assert.True(await this.ScalarAsync<bool>($"SELECT relforcerowsecurity FROM pg_class WHERE relname = '{table}';").ConfigureAwait(true), table);
        }

        Assert.Equal(
            4L,
            await this.ScalarAsync<long>(
                """
                SELECT count(*) FROM information_schema.columns
                WHERE table_name = 'omni_contact'
                  AND column_name IN ('display_name_override', 'provider_display_name', 'phone_source', 'phone_digits');
                """).ConfigureAwait(true));
        Assert.Equal(
            1L,
            await this.ScalarAsync<long>("SELECT count(*) FROM pg_indexes WHERE indexname = 'ix_omni_message_body_trgm';").ConfigureAwait(true));
    }

    [Fact]
    public async Task EachFilterAlone_ReturnsExactlyTheMatchingConversations()
    {
        Fixture f = await this.SeedFixtureAsync("filters").ConfigureAwait(true);

        Assert.Equal([f.C5, f.C4, f.C3, f.C2, f.C1], await this.IdsAsync(f.Org, new InboxQuery()).ConfigureAwait(true));

        Assert.Equal(Set(f.C1, f.C2, f.C5), await this.SetAsync(f.Org, new InboxQuery { ChannelAccountIds = [f.AccountA] }).ConfigureAwait(true));
        Assert.Equal(Set(f.C3, f.C4), await this.SetAsync(f.Org, new InboxQuery { ChannelAccountIds = [f.AccountB] }).ConfigureAwait(true));
        Assert.Equal(Set(f.C1, f.C2, f.C3, f.C4, f.C5), await this.SetAsync(f.Org, new InboxQuery { ChannelAccountIds = [f.AccountA, f.AccountB] }).ConfigureAwait(true));

        Assert.Equal(Set(f.C2), await this.SetAsync(f.Org, new InboxQuery { States = [ConversationState.Pending] }).ConfigureAwait(true));
        Assert.Equal(Set(f.C1, f.C3, f.C4, f.C5), await this.SetAsync(f.Org, new InboxQuery { States = [ConversationState.Open] }).ConfigureAwait(true));
        Assert.Empty(await this.SetAsync(f.Org, new InboxQuery { States = [ConversationState.Resolved] }).ConfigureAwait(true));

        Assert.Equal(Set(f.C4), await this.SetAsync(f.Org, new InboxQuery { Assignee = AssigneeFilter.Me }).ConfigureAwait(true));
        Assert.Equal(Set(f.C1, f.C2, f.C3, f.C5), await this.SetAsync(f.Org, new InboxQuery { Assignee = AssigneeFilter.Unassigned }).ConfigureAwait(true));
        Assert.Equal(Set(f.C4), await this.SetAsync(f.Org, new InboxQuery { Assignee = AssigneeFilter.Member, AssigneeMemberId = s_m1.Value }).ConfigureAwait(true));
        Assert.Empty(await this.SetAsync(f.Org, new InboxQuery { Assignee = AssigneeFilter.Member, AssigneeMemberId = s_m2.Value }).ConfigureAwait(true));

        Assert.Equal(Set(f.C1, f.C3), await this.SetAsync(f.Org, new InboxQuery { TagIds = [f.TagVip, f.TagNew] }).ConfigureAwait(true));
        Assert.Equal(Set(f.C1), await this.SetAsync(f.Org, new InboxQuery { TagIds = [f.TagVip, f.TagNew], TagMatchAll = true }).ConfigureAwait(true));
        Assert.Equal(Set(f.C1, f.C3), await this.SetAsync(f.Org, new InboxQuery { TagIds = [f.TagVip], TagMatchAll = true }).ConfigureAwait(true));

        // c5 was read by member 1 up to its head; every other conversation has an unread head for them.
        Assert.Equal(Set(f.C1, f.C2, f.C3, f.C4), await this.SetAsync(f.Org, new InboxQuery { UnreadOnly = true }).ConfigureAwait(true));
        Assert.Equal(Set(f.C1, f.C2, f.C3, f.C4, f.C5), await this.SetAsync(f.Org, new InboxQuery { UnreadOnly = true }, s_m2).ConfigureAwait(true));

        Assert.Equal(Set(f.C3), await this.SetAsync(f.Org, new InboxQuery { Phone = PhoneFilter.HasPhone }).ConfigureAwait(true));
        Assert.Equal(Set(f.C1, f.C2, f.C4, f.C5), await this.SetAsync(f.Org, new InboxQuery { Phone = PhoneFilter.NoPhone }).ConfigureAwait(true));

        Assert.Equal(Set(f.C3, f.C4), await this.SetAsync(f.Org, new InboxQuery { From = At(3), To = At(4) }).ConfigureAwait(true));
        Assert.Equal(Set(f.C5), await this.SetAsync(f.Org, new InboxQuery { From = At(5) }).ConfigureAwait(true));
        Assert.Equal(Set(f.C1, f.C2), await this.SetAsync(f.Org, new InboxQuery { To = At(2) }).ConfigureAwait(true));
    }

    [Fact]
    public async Task ReadNotReplied_IsAStrictSubsetOfUnreplied_AndDependsOnTheCallersReadPosition()
    {
        Fixture f = await this.SeedFixtureAsync("reply").ConfigureAwait(true);

        // c2 was answered; c1, c3, c4, c5 still wait. Only c5 was read by member 1.
        Assert.Equal(Set(f.C1, f.C3, f.C4, f.C5), await this.SetAsync(f.Org, new InboxQuery { Reply = ReplyFilter.Unreplied }).ConfigureAwait(true));
        Assert.Equal(Set(f.C5), await this.SetAsync(f.Org, new InboxQuery { Reply = ReplyFilter.ReadNotReplied }).ConfigureAwait(true));
        Assert.Empty(await this.SetAsync(f.Org, new InboxQuery { Reply = ReplyFilter.ReadNotReplied }, s_m2).ConfigureAwait(true));
        Assert.Equal(Set(f.C1, f.C3, f.C4, f.C5), await this.SetAsync(f.Org, new InboxQuery { Reply = ReplyFilter.Unreplied }, s_m2).ConfigureAwait(true));
    }

    [Fact]
    public async Task WaitingLongest_OrdersByWaitingSinceAndImpliesUnreplied()
    {
        Fixture f = await this.SeedFixtureAsync("waiting").ConfigureAwait(true);

        Assert.Equal(
            [f.C1, f.C3, f.C4, f.C5],
            await this.IdsAsync(f.Org, new InboxQuery { Sort = ConversationSort.WaitingLongest }).ConfigureAwait(true));
        Assert.Equal(
            [f.C1, f.C3, f.C4, f.C5],
            await this.IdsAsync(f.Org, new InboxQuery { Sort = ConversationSort.WaitingLongest, Reply = ReplyFilter.Unreplied }).ConfigureAwait(true));
    }

    [Fact]
    public async Task Search_UnaccentedNamePhoneDigitsAndMessageBodies_AndLikeWildcardsAreLiteral()
    {
        Fixture f = await this.SeedFixtureAsync("search").ConfigureAwait(true);
        _ = await _stores!.OutboundMessages.AppendInternalNoteAsync(f.Org, f.C4, Guid.CreateVersion7(), s_m1, "ghi chú nội bộ: khách quen").ConfigureAwait(true);

        Assert.Equal(Set(f.C1), await this.SetAsync(f.Org, new InboxQuery { Text = "nguyen" }).ConfigureAwait(true));
        Assert.Equal(Set(f.C1), await this.SetAsync(f.Org, new InboxQuery { Text = "NGUYỄN văn" }).ConfigureAwait(true));
        Assert.Equal(Set(f.C2), await this.SetAsync(f.Org, new InboxQuery { Text = "tran thi bich" }).ConfigureAwait(true));

        // Phone digits (detected from c3's message) and the same digits typed with separators.
        Assert.Contains(f.C3, await this.SetAsync(f.Org, new InboxQuery { Text = "0912345678" }).ConfigureAwait(true));
        Assert.Equal(Set(f.C3), await this.SetAsync(f.Org, new InboxQuery { Text = "912 345" }).ConfigureAwait(true));
        Assert.Equal(Set(f.C3), await this.SetAsync(f.Org, new InboxQuery { Text = "0912.345.678" }).ConfigureAwait(true));

        // Message bodies of every direction, unaccented, including agent-only internal notes.
        Assert.Equal(Set(f.C2), await this.SetAsync(f.Org, new InboxQuery { Text = "ao khoac" }).ConfigureAwait(true));
        Assert.Equal(Set(f.C2), await this.SetAsync(f.Org, new InboxQuery { Text = "da gui hang" }).ConfigureAwait(true));
        Assert.Equal(Set(f.C4), await this.SetAsync(f.Org, new InboxQuery { Text = "don hang" }).ConfigureAwait(true));
        Assert.Equal(Set(f.C4), await this.SetAsync(f.Org, new InboxQuery { Text = "ghi chu noi bo" }).ConfigureAwait(true));

        // Four or more digits also search phone numbers: "1234" is inside c3's detected 0912345678 as well as c4's order code.
        Assert.Equal(Set(f.C3, f.C4), await this.SetAsync(f.Org, new InboxQuery { Text = "dh1234" }).ConfigureAwait(true));

        // LIKE metacharacters in the search text are literal.
        Assert.Empty(await this.SetAsync(f.Org, new InboxQuery { Text = "%" }).ConfigureAwait(true));
        Assert.Empty(await this.SetAsync(f.Org, new InboxQuery { Text = "_" }).ConfigureAwait(true));
        Assert.Empty(await this.SetAsync(f.Org, new InboxQuery { Text = "x'; DROP TABLE omni_contact; --" }).ConfigureAwait(true));
        Assert.Equal(5, (await this.SetAsync(f.Org, new InboxQuery()).ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task CombinedFilterAndSearch_IntersectsEveryCriterion()
    {
        Fixture f = await this.SeedFixtureAsync("combined").ConfigureAwait(true);

        InboxQuery combined = new()
        {
            Text = "xin chao",
            ChannelAccountIds = [f.AccountA],
            TagIds = [f.TagVip],
            Reply = ReplyFilter.Unreplied,
            Phone = PhoneFilter.NoPhone,
            States = [ConversationState.Open],
            Assignee = AssigneeFilter.Unassigned,
            UnreadOnly = true,
            From = At(0),
            To = At(1),
        };
        Assert.Equal(Set(f.C1), await this.SetAsync(f.Org, combined).ConfigureAwait(true));

        Assert.Empty(await this.SetAsync(f.Org, combined with { Phone = PhoneFilter.HasPhone }).ConfigureAwait(true));
        Assert.Empty(await this.SetAsync(f.Org, combined with { Text = "tu van" }).ConfigureAwait(true));
        Assert.Empty(await this.SetAsync(f.Org, combined with { ChannelAccountIds = [f.AccountB] }).ConfigureAwait(true));
    }

    [Fact]
    public async Task QueryRows_CarryHasPhoneAndLastOutboundAndWaitingSince()
    {
        Fixture f = await this.SeedFixtureAsync("rows").ConfigureAwait(true);

        InboxPage page = await _query!.QueryAsync(f.Org, s_m1, false, new InboxQuery(), 0, Guid.Empty, 50).ConfigureAwait(true);
        Dictionary<Guid, ConversationSummary> rows = page.Rows.ToDictionary(static r => r.Conversation.Id);

        Assert.True(rows[f.C3].HasPhone);
        Assert.False(rows[f.C1].HasPhone);
        Assert.Equal(At(2), rows[f.C2].LastOutboundAt);
        Assert.Null(rows[f.C1].LastOutboundAt);
        Assert.Null(rows[f.C2].Conversation.WaitingSince);
        Assert.Equal(At(0), rows[f.C1].Conversation.WaitingSince);
        Assert.Equal(2, rows[f.C1].TagIds.Count);
        _ = Assert.Single(rows[f.C3].TagIds);

        IReadOnlyList<ConversationSummary> byId = await _query.GetRowsAsync(f.Org, MemberId.Empty, [f.C3, Guid.CreateVersion7()]).ConfigureAwait(true);
        ConversationSummary single = Assert.Single(byId);
        Assert.Equal(f.C3, single.Conversation.Id);
        Assert.True(single.HasPhone);
    }

    [Theory]
    [InlineData(ConversationSort.LastMessageDesc)]
    [InlineData(ConversationSort.WaitingLongest)]
    public async Task KeysetPaging_HasNoDuplicatesOrGaps_AcrossTiesSubMillisecondTimesAndLiveInserts(ConversationSort sort)
    {
        OrganizationId org = await this.SeedOrgAsync("paging").ConfigureAwait(true);
        Guid account = await this.NewAccountAsync(org).ConfigureAwait(true);
        List<Guid> all = [];
        for (int i = 0; i < 30; i++)
        {
            // Five conversations share each millisecond but differ below it (and some are exactly equal).
            DateTimeOffset at = At(0).AddMilliseconds(i / 5).AddTicks(i % 2 == 0 ? 0 : 37 * (i % 5));
            all.Add(await this.ReceiveAsync(org, account, $"t{i}", $"u{i}", $"Khách {i}", $"m{i}", "alo", at).ConfigureAwait(true));
        }

        InboxQuery query = new() { Sort = sort };
        List<Guid> seen = [];
        long key = 0;
        Guid cursor = Guid.Empty;
        bool inserted = false;
        Guid late = Guid.Empty;
        for (int guard = 0; guard < 20; guard++)
        {
            InboxPage page = await _query!.QueryAsync(org, s_m1, false, query, key, cursor, 7).ConfigureAwait(true);
            seen.AddRange(page.Rows.Select(static r => r.Conversation.Id));
            if (page.Rows.Count > 0)
            {
                ConversationRecord last = page.Rows[^1].Conversation;
                key = (sort == ConversationSort.WaitingLongest ? last.WaitingSince : last.LastMessageAt)!.Value.ToUnixTimeMilliseconds();
                cursor = last.Id;
            }

            if (!inserted)
            {
                // A live insert between pages (newer for LastMessageDesc, later for WaitingLongest) never disturbs the tail.
                late = await this.ReceiveAsync(org, account, "late", "ulate", "Khách muộn", "mlate", "alo", At(60)).ConfigureAwait(true);
                inserted = true;
            }

            if (!page.HasMore)
            {
                break;
            }
        }

        Assert.Equal(seen.Count, seen.Distinct().Count());
        Assert.Equal(Set([.. all]), [.. seen.Where(id => id != late)]);
        if (sort == ConversationSort.WaitingLongest)
        {
            // A later waiting time sorts after the cursor, so it may legitimately appear once at the very end.
            Assert.True(!seen.Contains(late) || seen[^1] == late);
        }
        else
        {
            Assert.DoesNotContain(late, seen);
            // Descending: the whole first-pass order matches a single big query without the late row.
            List<Guid> reference = await this.IdsAsync(org, query).ConfigureAwait(true);
            Assert.Equal(reference.Where(id => id != late), seen);
        }
    }

    [Fact]
    public async Task Visibility_AssignedOnlyModeHidesOtherAgentsConversations_ManagersSeeAll()
    {
        Fixture f = await this.SeedFixtureAsync("visibility").ConfigureAwait(true);
        _ = await _routing!.SaveSettingsAsync(
            f.Org,
            new RoutingSettings { ChannelAccountId = f.AccountA, Visibility = VisibilityMode.AssignedOnly },
            [],
            false,
            s_m1).ConfigureAwait(true);

        InboxPage agent = await _query!.QueryAsync(f.Org, s_m2, true, new InboxQuery(), 0, Guid.Empty, 50).ConfigureAwait(true);
        Assert.Equal(Set(f.C3, f.C4), [.. agent.Rows.Select(static r => r.Conversation.Id)]);

        InboxPage assigned = await _query.QueryAsync(f.Org, s_m1, true, new InboxQuery(), 0, Guid.Empty, 50).ConfigureAwait(true);
        Assert.Equal(Set(f.C3, f.C4), [.. assigned.Rows.Select(static r => r.Conversation.Id)]);

        InboxPage manager = await _query.QueryAsync(f.Org, s_m2, false, new InboxQuery(), 0, Guid.Empty, 50).ConfigureAwait(true);
        Assert.Equal(5, manager.Rows.Count);

        // The visibility predicate also applies to text search.
        InboxPage hidden = await _query.QueryAsync(f.Org, s_m2, true, new InboxQuery { Text = "nguyen" }, 0, Guid.Empty, 50).ConfigureAwait(true);
        Assert.Empty(hidden.Rows);
    }

    [Fact]
    public async Task OrganizationB_SeesNothingOfOrganizationA()
    {
        Fixture f = await this.SeedFixtureAsync("isolation").ConfigureAwait(true);
        OrganizationId orgB = await this.SeedOrgAsync("isolation-b").ConfigureAwait(true);
        Guid accountB = await this.NewAccountAsync(orgB).ConfigureAwait(true);
        Guid ownConversation = await this.ReceiveAsync(orgB, accountB, "tb", "ub", "Nguyễn B", "mb", "xin chào", At(0)).ConfigureAwait(true);

        Assert.Equal(Set(ownConversation), await this.SetAsync(orgB, new InboxQuery { Text = "nguyen" }).ConfigureAwait(true));
        Assert.Empty(await this.SetAsync(orgB, new InboxQuery { ChannelAccountIds = [f.AccountA] }).ConfigureAwait(true));
        Assert.Empty(await this.SetAsync(orgB, new InboxQuery { TagIds = [f.TagVip] }).ConfigureAwait(true));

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
        Assert.Equal(Set(conversation), await this.SetAsync(org, new InboxQuery { Text = "anh an vip" }).ConfigureAwait(true));
        Assert.Equal("Anh An VIP", (await _query.GetRowsAsync(org, MemberId.Empty, [conversation]).ConfigureAwait(true))[0].ContactDisplayName);

        ContactProfile cleared = (await _query.UpdateContactAsync(org, contact, null, null, At(3)).ConfigureAwait(true))!;
        Assert.Equal("An Nguyen (Zalo)", cleared.DisplayName);
        Assert.Equal(Set(conversation), await this.SetAsync(org, new InboxQuery { Text = "an nguyen" }).ConfigureAwait(true));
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

        Assert.Equal(Set(f.C3, f.C4), await this.SetAsync(f.Org, new InboxQuery { UnreadOnly = true }, s_m2).ConfigureAwait(true));
        Assert.Equal(Set(f.C1, f.C5), await this.SetAsync(f.Org, new InboxQuery { Reply = ReplyFilter.ReadNotReplied }, s_m2).ConfigureAwait(true));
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

    private static string ReadMigration0007()
    {
        Assembly infra = typeof(SqlMigrationRunner).Assembly;
        using Stream stream = infra.GetManifestResourceStream("Nx.Infrastructure.Migrations.Scripts.0007_omnichannel_inbox_query.sql")
            ?? throw new InvalidOperationException("Missing 0007 migration resource.");
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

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

    private async Task<List<Guid>> IdsAsync(OrganizationId org, InboxQuery query, MemberId? caller = null)
    {
        InboxPage page = await _query!.QueryAsync(org, caller ?? s_m1, false, query, 0, Guid.Empty, 100).ConfigureAwait(false);
        return [.. page.Rows.Select(static r => r.Conversation.Id)];
    }

    private async Task<HashSet<Guid>> SetAsync(OrganizationId org, InboxQuery query, MemberId? caller = null)
        => [.. await this.IdsAsync(org, query, caller).ConfigureAwait(false)];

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

    private async Task<T> ScalarAsync<T>(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            object? value = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            return (T)value!;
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
