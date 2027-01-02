// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Application.Retention;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Retention;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Retention;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Reading;

/// <summary>Unread and mention counts after a concurrent mention and for messages a member deleted for themselves.</summary>
[Trait("Category", "Integration")]
public sealed class UnreadCountStoreIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;
    private PostgresRoomPreferenceStore _preferences = null!;
    private PostgresMessageMutationStore _mutations = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _preferences = new PostgresRoomPreferenceStore(_db.Runtime);
        _mutations = new PostgresMessageMutationStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task MarkRead_MentionCommittedWhileItWaitsForTheMemberRow_IsCounted()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("unrace", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        _ = await this.SendAsync(organization, room, members[0]).ConfigureAwait(true);

        NpgsqlConnection sender = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = sender.ConfigureAwait(true);
        NpgsqlTransaction send = await sender.BeginTransactionAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable transaction = send.ConfigureAwait(true);

        // What the fan-out of a send that mentions the member writes; the bump holds the member's row.
        foreach (string sql in new[]
        {
            "INSERT INTO message_mention (organization_id, room_id, seq, member_id, created_at) VALUES ($1, $2, 1, $3, now());",
            "UPDATE room_member SET mention_count = mention_count + 1 WHERE organization_id = $1 AND room_id = $2 AND member_id = $3;",
        })
        {
            using NpgsqlCommand command = new(sql, sender, send);
            _ = command.Parameters.AddWithValue(organization.Value);
            _ = command.Parameters.AddWithValue(room.Value);
            _ = command.Parameters.AddWithValue(members[1].Value);
            _ = await command.ExecuteNonQueryAsync().ConfigureAwait(true);
        }

        Task<(long LastReadSeq, int MentionCount)?> read = Task.Run(() => _db.Timeline.MarkRoomReadAsync(organization, room, members[1], 0L));

        // The commit waits until mark-read is seen blocked on the row.
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        while (await _db.AdminScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND usename = 'nx_runtime'").ConfigureAwait(true) == 0)
        {
            limit.Token.ThrowIfCancellationRequested();
            Assert.False(read.IsCompleted);
            await Task.Yield();
        }

        await send.CommitAsync().ConfigureAwait(true);

        Assert.Equal(1, (await read.ConfigureAwait(true))!.Value.MentionCount);
        Assert.Equal(1, await this.StoredMentionCountAsync(room, members[1]).ConfigureAwait(true));
    }

    [Fact]
    public async Task Hide_WhileARecallOfTheMessageIsInFlight_DoesNotDeadlock()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("undead", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        MessageId message = await this.SendAsync(organization, room, members[0], mentions: [members[1]]).ConfigureAwait(true);

        NpgsqlConnection recaller = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = recaller.ConfigureAwait(true);
        NpgsqlTransaction recall = await recaller.BeginTransactionAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable transaction = recall.ConfigureAwait(true);

        // A recall's locks in its order: the message first, the rows of the members it mentioned later.
        await LockAsync("SELECT 1 FROM message WHERE organization_id = $1 AND id = $2 FOR UPDATE", message.Value).ConfigureAwait(true);

        Task<HistoryHideOutcome> hide = Task.Run(() => _preferences.HideMessageForMemberAsync(organization, room, members[1], message, _db.Now));

        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        while (await _db.AdminScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND usename = 'nx_runtime'").ConfigureAwait(true) == 0)
        {
            limit.Token.ThrowIfCancellationRequested();
            Assert.False(hide.IsCompleted);
            await Task.Yield();
        }

        await LockAsync("SELECT 1 FROM room_member WHERE organization_id = $1 AND member_id = $2 FOR UPDATE", members[1].Value).ConfigureAwait(true);
        await recall.CommitAsync().ConfigureAwait(true);

        Assert.Equal(HistoryHideOutcome.Changed, await hide.ConfigureAwait(true));

        async Task LockAsync(string sql, Guid id)
        {
            using NpgsqlCommand command = new(sql, recaller, recall);
            _ = command.Parameters.AddWithValue(organization.Value);
            _ = command.Parameters.AddWithValue(id);
            _ = await command.ExecuteScalarAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Hide_MessageOfAnotherRoomOrByANonMember_IsNotFound()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("unfound", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        RoomId other = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], [members[0]]).ConfigureAwait(true);
        MessageId inRoom = await this.SendAsync(organization, room, members[0]).ConfigureAwait(true);
        MessageId elsewhere = await this.SendAsync(organization, other, members[0]).ConfigureAwait(true);

        Assert.Equal(HistoryHideOutcome.NotFound, await _preferences.HideMessageForMemberAsync(organization, room, members[1], elsewhere, _db.Now).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.NotFound, await _preferences.HideMessageForMemberAsync(organization, other, members[1], elsewhere, _db.Now).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.NotFound, await _preferences.HideMessageForMemberAsync(organization, room, MemberId.NewVersion7(), inRoom, _db.Now).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_hidden WHERE organization_id = $1", organization.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task HiddenMessages_LeaveTheListCounts_ForThatMemberOnly()
    {
        Scenario s = await this.SeedScenarioAsync("unlist").ConfigureAwait(true);

        // Hidden: a plain message, a mention and an "@all". Visible: one of each.
        Assert.Equal((3, 1, 1), await this.CountsAsync(s.Organization, s.Hider, s.Room).ConfigureAwait(true));
        Assert.Equal((6, 2, 2), await this.CountsAsync(s.Organization, s.Other, s.Room).ConfigureAwait(true));
        Assert.Equal((6, 2, 2), await this.CountsAsync(s.ForeignOrganization, s.ForeignMember, s.ForeignRoom).ConfigureAwait(true));
    }

    [Fact]
    public async Task List_AfterMoreHiddenMessagesThanAHashHolds_StillAnswersWithTheRightCounts()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("unmany", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);

        // 40,000 messages that one member then deletes for themselves, and seven they keep, one of them an "@all".
        _ = await _db.AdminScalarAsync<long>(
            """
            WITH filled AS (
                INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body, mention_all, created_at)
                SELECT $1, gen_random_uuid(), $2, s, s, $3, 0, 'x', s = 40001, now()
                FROM generate_series(1, 40007) AS s
                RETURNING 1
            )
            SELECT count(*) FROM filled
            """,
            organization.Value,
            room.Value,
            members[0].Value).ConfigureAwait(true);

        // Statistics first, so that the foreign key checks of the next insert use the index.
        await _db.ExecAdminAsync($"UPDATE room SET last_seq = 40007 WHERE id = '{room.Value}'; ANALYZE message;").ConfigureAwait(true);
        _ = await _db.AdminScalarAsync<long>(
            """
            WITH hidden AS (
                INSERT INTO message_hidden (organization_id, room_id, message_id, member_id, hidden_at)
                SELECT organization_id, room_id, id, $3, now() FROM message WHERE organization_id = $1 AND room_id = $2 AND seq <= 40000
                RETURNING 1
            )
            SELECT count(*) FROM hidden
            """,
            organization.Value,
            room.Value,
            members[1].Value).ConfigureAwait(true);
        await _db.ExecAdminAsync("ANALYZE message_hidden;").ConfigureAwait(true);

        // For these sessions only: a hash holds a few thousand ids, and a statement that scans the hidden ids once for every
        // message runs into the timeout.
        NpgsqlConnectionStringBuilder small = new(_db.RuntimeConnectionString) { Options = "-c work_mem=64kB -c statement_timeout=10s" };
        NpgsqlDataSource limited = PostgresDataSourceFactory.Create(small.ConnectionString);
        await using ConfiguredAsyncDisposable scope = limited.ConfigureAwait(true);
        PostgresRoomTimelineStore timeline = new(limited);

        RoomSummaryRecord hider = Assert.Single(await timeline.SyncRoomsAsync(organization, members[1]).ConfigureAwait(true));
        RoomSummaryRecord other = Assert.Single(await timeline.SyncRoomsAsync(organization, members[2]).ConfigureAwait(true));

        Assert.Equal((7, 1), (hider.UnreadCountCapped, hider.AllMentionCountCapped));
        Assert.Equal((100, 1), (other.UnreadCountCapped, other.AllMentionCountCapped));
    }

    [Fact]
    public async Task HiddenMention_StaysOutAfterMarkRead()
    {
        Scenario s = await this.SeedScenarioAsync("unread").ConfigureAwait(true);

        (long LastReadSeq, int MentionCount)? read = await _db.Timeline.MarkRoomReadAsync(s.Organization, s.Room, s.Hider, 0L).ConfigureAwait(true);

        Assert.Equal(1, read!.Value.MentionCount);
        Assert.Equal((3, 1, 1), await this.CountsAsync(s.Organization, s.Hider, s.Room).ConfigureAwait(true));
        Assert.Equal(2, (await _db.Timeline.MarkRoomReadAsync(s.Organization, s.Room, s.Other, 0L).ConfigureAwait(true))!.Value.MentionCount);
        Assert.Equal(2, await this.StoredMentionCountAsync(s.ForeignRoom, s.ForeignMember).ConfigureAwait(true));
    }

    [Fact]
    public async Task HiddenMention_StaysOutAfterARecall()
    {
        Scenario s = await this.SeedScenarioAsync("unrecall").ConfigureAwait(true);

        MessageMutationResult recalled = await _mutations
            .RecallMessageAsync(s.Organization, s.Room, s.VisibleMention, s.Sender, canRecallOwn: true, canRemoveOthers: false, ChatDomainPolicy.AuthorRecallWindow, _db.Now)
            .ConfigureAwait(true);

        Assert.Equal(MessageMutationStatus.Updated, recalled.Status);
        Assert.Equal((2, 1, 0), await this.CountsAsync(s.Organization, s.Hider, s.Room).ConfigureAwait(true));
        Assert.Equal((5, 2, 1), await this.CountsAsync(s.Organization, s.Other, s.Room).ConfigureAwait(true));
        Assert.Equal((6, 2, 2), await this.CountsAsync(s.ForeignOrganization, s.ForeignMember, s.ForeignRoom).ConfigureAwait(true));
    }

    [Fact]
    public async Task HiddenMention_StaysOutAfterAPurge()
    {
        Scenario s = await this.SeedScenarioAsync("unpurge").ConfigureAwait(true);
        await _db.ExecAdminAsync(
            $"UPDATE message SET expires_at = '{_db.Now.AddHours(-2).UtcDateTime:yyyy-MM-dd HH:mm:ss}+00' WHERE id = '{s.VisibleMention.Value}';").ConfigureAwait(true);
        RetentionPurgeService purge = new(
            new PostgresRetentionStore(_db.Runtime),
            new PostgresStorageObjectDeletionQueue(_db.Runtime),
            new FakeStoredObjectClient(),
            new GlobalRetentionPolicyProvider(RetentionPolicy.Defaults),
            _db.Time,
            RetentionFailureLogger.Instance);

        _ = await purge.PurgeOrganizationAsync(s.Organization, default).ConfigureAwait(true);

        Assert.Equal((2, 1, 0), await this.CountsAsync(s.Organization, s.Hider, s.Room).ConfigureAwait(true));
        Assert.Equal((5, 2, 1), await this.CountsAsync(s.Organization, s.Other, s.Room).ConfigureAwait(true));
        Assert.Equal((6, 2, 2), await this.CountsAsync(s.ForeignOrganization, s.ForeignMember, s.ForeignRoom).ConfigureAwait(true));
    }

    // Two organizations with the same six messages: plain, mention, "@all", then the same three again. In the first one a
    // mentioned member deleted the first three for themselves.
    private async Task<Scenario> SeedScenarioAsync(string slug)
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync(slug, 3).ConfigureAwait(true);
        (OrganizationId foreign, List<MemberId> foreigners) = await _db.SeedOrganizationAsync(slug + "-b", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        RoomId foreignRoom = await _db.CreateChannelAsync(foreign, RoomKind.PublicChannel, foreigners[0], foreigners).ConfigureAwait(true);

        List<MessageId> sent = [];
        for (int i = 0; i < 2; i++)
        {
            sent.Add(await this.SendAsync(organization, room, members[0]).ConfigureAwait(true));
            sent.Add(await this.SendAsync(organization, room, members[0], mentions: [members[1], members[2]]).ConfigureAwait(true));
            sent.Add(await this.SendAsync(organization, room, members[0], mentionAll: true).ConfigureAwait(true));
            _ = await this.SendAsync(foreign, foreignRoom, foreigners[0]).ConfigureAwait(true);
            _ = await this.SendAsync(foreign, foreignRoom, foreigners[0], mentions: [foreigners[1]]).ConfigureAwait(true);
            _ = await this.SendAsync(foreign, foreignRoom, foreigners[0], mentionAll: true).ConfigureAwait(true);
        }

        foreach (MessageId hidden in sent.Take(3))
        {
            Assert.Equal(HistoryHideOutcome.Changed, await _preferences.HideMessageForMemberAsync(organization, room, members[1], hidden, _db.Now).ConfigureAwait(true));
        }

        return new Scenario(organization, room, members[0], members[1], members[2], sent[4], foreign, foreignRoom, foreigners[1]);
    }

    private async Task<MessageId> SendAsync(
        OrganizationId organization,
        RoomId room,
        MemberId sender,
        IReadOnlyList<MemberId>? mentions = null,
        bool mentionAll = false)
    {
        ChatStoreAppendResult sent = await _db.Timeline
            .AppendMessageAsync(organization, _db.Request(room, sender, "hello", mentions: mentions, mentionAll: mentionAll))
            .ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, sent.Status);
        return sent.Message!.Id;
    }

    private async Task<(int Unread, int AllMentions, int Mentions)> CountsAsync(OrganizationId organization, MemberId member, RoomId room)
    {
        IReadOnlyList<RoomSummaryRecord> rooms = await _db.Timeline.SyncRoomsAsync(organization, member).ConfigureAwait(true);
        RoomSummaryRecord summary = rooms.Single(r => r.RoomId == room);
        return (summary.UnreadCountCapped, summary.AllMentionCountCapped, summary.MentionCount);
    }

    private Task<int> StoredMentionCountAsync(RoomId room, MemberId member)
        => _db.AdminScalarAsync<int>("SELECT mention_count FROM room_member WHERE room_id = $1 AND member_id = $2", room.Value, member.Value);

    private sealed record Scenario(
        OrganizationId Organization,
        RoomId Room,
        MemberId Sender,
        MemberId Hider,
        MemberId Other,
        MessageId VisibleMention,
        OrganizationId ForeignOrganization,
        RoomId ForeignRoom,
        MemberId ForeignMember);
}
