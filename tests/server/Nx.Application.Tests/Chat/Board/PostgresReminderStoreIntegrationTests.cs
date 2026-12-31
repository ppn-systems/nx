// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Board;
using Xunit;

namespace Nx.Application.Tests.Chat.Board;

/// <summary>A reminder whose time came, on PostgreSQL under the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresReminderStoreIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;
    private PostgresRoomBoardStore _store = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync(withDevices: true).ConfigureAwait(false);
        _store = new PostgresRoomBoardStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task DueReminder_IsMarked_WrittenAndQueuedForTheMembersToAlert_InItsOwnOrganizationOnly()
    {
        (OrganizationId a, List<MemberId> m) = await _db.SeedOrganizationAsync("rema", 6).ConfigureAwait(true);
        (OrganizationId b, List<MemberId> others) = await _db.SeedOrganizationAsync("remb", 2).ConfigureAwait(true);
        (MemberId creator, MemberId plain, MemberId muted, MemberId silent, MemberId mentions, MemberId removed) = (m[0], m[1], m[2], m[3], m[4], m[5]);
        RoomId room = await _db.CreateChannelAsync(a, RoomKind.PrivateChannel, creator, m).ConfigureAwait(true);
        RoomId other = await _db.CreateChannelAsync(b, RoomKind.PublicChannel, others[0], others).ConfigureAwait(true);
        await this.SetAsync(room, muted, $"muted_until = '{_db.Now.AddDays(1):O}'").ConfigureAwait(true);
        await this.SetAsync(room, creator, $"muted_until = '{_db.Now.AddDays(1):O}', notify_level = 3").ConfigureAwait(true);
        await this.SetAsync(room, silent, "notify_level = 3").ConfigureAwait(true);
        await this.SetAsync(room, mentions, "notify_level = 2").ConfigureAwait(true);
        await _db.ExecAdminAsync($"DELETE FROM room_member WHERE room_id = '{room.Value}' AND member_id = '{removed.Value}'").ConfigureAwait(true);
        RoomBoardItemRecord due = await this.AddAsync(a, room, creator, _db.Now.AddMinutes(-1)).ConfigureAwait(true);
        RoomBoardItemRecord later = await this.AddAsync(b, other, others[0], _db.Now.AddHours(1)).ConfigureAwait(true);

        List<MessageRecord> lines = await this.PassAsync(a).ConfigureAwait(true);

        MessageRecord line = Assert.Single(lines);
        Assert.Equal((room, creator, MessageKind.System, RoomSystemEventCodes.ReminderDue), (line.RoomId, line.SenderId, line.Kind, line.Body));
        Assert.Equal(
            new[] { creator.Value, plain.Value, mentions.Value }.Order().Select(id => (a.Value, id, line.RoomSeq, (short)NotificationReason.ReminderDue)),
            await this.OutboxAsync().ConfigureAwait(true));
        Assert.True(await this.IsFiredAsync(due).ConfigureAwait(true));
        Assert.False(await this.IsFiredAsync(later).ConfigureAwait(true));
        Assert.Equal(0, await this.LinesAsync(other).ConfigureAwait(true));
        Assert.Empty(await this.PassAsync(a).ConfigureAwait(true));
        Assert.Empty(await this.PassAsync(b).ConfigureAwait(true));
    }

    [Fact]
    public async Task TwoPassesAtTheSameTime_WriteOneLineAndOneRowEach()
    {
        (OrganizationId organization, MemberId owner, RoomId room) = await this.SeedRoomAsync("remtwo").ConfigureAwait(true);
        RoomBoardItemRecord item = await this.AddAsync(organization, room, owner, _db.Now).ConfigureAwait(true);
        DueReminder due = new(item.Id, room, _db.Now);

        MessageRecord?[] results = await Task.WhenAll(
            _store.FireReminderAsync(organization, due, _db.Now),
            _store.FireReminderAsync(organization, due, _db.Now)).ConfigureAwait(true);

        _ = Assert.Single(results, static line => line is not null);
        Assert.Equal(1, await this.LinesAsync(room).ConfigureAwait(true));
        _ = Assert.Single(await this.OutboxAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task WhenTheRowsCannotBeQueued_NothingIsMarkedOrWritten_AndTheNextPassFiresOnce()
    {
        (OrganizationId organization, MemberId owner, RoomId room) = await this.SeedRoomAsync("remfail").ConfigureAwait(true);
        RoomBoardItemRecord item = await this.AddAsync(organization, room, owner, _db.Now).ConfigureAwait(true);
        await _db.ExecAdminAsync(
            """
            CREATE FUNCTION refuse_outbox() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'refused'; END $$;
            CREATE TRIGGER refuse_outbox BEFORE INSERT ON notification_outbox FOR EACH ROW EXECUTE FUNCTION refuse_outbox();
            """).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<PostgresException>(() => this.PassAsync(organization)).ConfigureAwait(true);

        Assert.False(await this.IsFiredAsync(item).ConfigureAwait(true));
        Assert.Equal(0, await this.LinesAsync(room).ConfigureAwait(true));

        await _db.ExecAdminAsync("DROP TRIGGER refuse_outbox ON notification_outbox").ConfigureAwait(true);
        _ = Assert.Single(await this.PassAsync(organization).ConfigureAwait(true));
        Assert.Empty(await this.PassAsync(organization).ConfigureAwait(true));
        Assert.Equal(1, await this.LinesAsync(room).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(61, null, false)]
    [InlineData(59, null, true)]
    [InlineData(1, "closed_at", false)]
    [InlineData(1, "archived_at", false)]
    public async Task LateOrShut_IsMarkedWithoutALineOrARow(int minutesAgo, string? shut, bool alerts)
    {
        (OrganizationId organization, MemberId owner, RoomId room) = await this.SeedRoomAsync("remlate").ConfigureAwait(true);
        RoomBoardItemRecord item = await this.AddAsync(organization, room, owner, _db.Now.AddMinutes(-minutesAgo)).ConfigureAwait(true);
        if (shut is not null)
        {
            await _db.ExecAdminAsync($"UPDATE room SET {shut} = now() WHERE id = '{room.Value}'").ConfigureAwait(true);
        }

        List<MessageRecord> lines = await this.PassAsync(organization).ConfigureAwait(true);

        Assert.True(await this.IsFiredAsync(item).ConfigureAwait(true));
        Assert.Equal(alerts ? 1 : 0, lines.Count);
        Assert.Equal(alerts ? 1 : 0, (await this.OutboxAsync().ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task DeletedOrMoved_DoesNotFire_AndAFiredOneMovedForwardFiresAgain()
    {
        (OrganizationId organization, MemberId owner, RoomId room) = await this.SeedRoomAsync("remmove").ConfigureAwait(true);
        RoomBoardItemRecord deleted = await this.AddAsync(organization, room, owner, _db.Now).ConfigureAwait(true);
        RoomBoardItemRecord moved = await this.AddAsync(organization, room, owner, _db.Now).ConfigureAwait(true);
        Assert.True(await _store.DeleteRoomBoardItemAsync(organization, room, deleted.Id).ConfigureAwait(true));
        _ = await _store.UpdateRoomBoardItemAsync(organization, moved with { DueAt = _db.Now.AddDays(1) }, keepDueAt: false).ConfigureAwait(true);
        // A pass that listed them before the change and the delete claims nothing.
        Assert.Null(await _store.FireReminderAsync(organization, new DueReminder(moved.Id, room, _db.Now), _db.Now).ConfigureAwait(true));
        Assert.Empty(await this.PassAsync(organization).ConfigureAwait(true));

        _db.Time.Advance(TimeSpan.FromDays(1));
        _ = Assert.Single(await this.PassAsync(organization).ConfigureAwait(true));

        // A change that keeps the time leaves it fired.
        _ = await _store.UpdateRoomBoardItemAsync(organization, moved with { Title = "t2" }, keepDueAt: true).ConfigureAwait(true);
        Assert.Empty(await this.PassAsync(organization).ConfigureAwait(true));
        _ = await _store.UpdateRoomBoardItemAsync(organization, moved with { DueAt = _db.Now.AddDays(1) }, keepDueAt: false).ConfigureAwait(true);
        _db.Time.Advance(TimeSpan.FromDays(1));
        _ = Assert.Single(await this.PassAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task KeepingTheTimeOfAnItemSavedAsANoteMeanwhile_StoresTheTimeSent()
    {
        (OrganizationId organization, MemberId owner, RoomId room) = await this.SeedRoomAsync("remkeep").ConfigureAwait(true);
        RoomBoardItemRecord item = await this.AddAsync(organization, room, owner, _db.Now).ConfigureAwait(true);
        _ = await _store.UpdateRoomBoardItemAsync(organization, item with { Kind = RoomBoardItemKind.Note, DueAt = null }, keepDueAt: false).ConfigureAwait(true);

        RoomBoardItemRecord? saved = await _store.UpdateRoomBoardItemAsync(organization, item, keepDueAt: true).ConfigureAwait(true);

        Assert.Equal(item.DueAt, saved!.DueAt);
        _ = Assert.Single(await this.PassAsync(organization).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 2)]
    public async Task DirectRoom_AlertsNobody_OnceMessagesAreNoLongerAllowed(bool allowed, int rows)
    {
        (OrganizationId organization, List<MemberId> m) = await _db.SeedOrganizationAsync("remdm", 2).ConfigureAwait(true);
        RoomId room = await _db.OpenDirectAsync(organization, m[0], m[1]).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE member SET allow_stranger_messages = {allowed} WHERE id = '{m[1].Value}'").ConfigureAwait(true);
        _ = await this.AddAsync(organization, room, m[0], _db.Now).ConfigureAwait(true);

        List<MessageRecord> lines = await this.PassAsync(organization).ConfigureAwait(true);

        Assert.Equal(allowed ? 1 : 0, lines.Count);
        Assert.Equal(allowed ? 1L : 0L, await this.LinesAsync(room).ConfigureAwait(true));
        Assert.Equal(rows, (await this.OutboxAsync().ConfigureAwait(true)).Count);
        Assert.True(await _db.AdminScalarAsync<bool>("SELECT bool_and(fired_at IS NOT NULL) FROM room_board_item WHERE room_id = $1", room.Value).ConfigureAwait(true));
    }

    private async Task<(OrganizationId Organization, MemberId Owner, RoomId Room)> SeedRoomAsync(string slug)
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync(slug, 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], [members[0]]).ConfigureAwait(true);
        return (organization, members[0], room);
    }

    private async Task<RoomBoardItemRecord> AddAsync(OrganizationId organization, RoomId room, MemberId author, DateTimeOffset due)
    {
        RoomBoardItemRecord item = new()
        {
            OrganizationId = organization,
            Id = BoardItemId.NewVersion7(),
            RoomId = room,
            AuthorId = author,
            Kind = RoomBoardItemKind.Reminder,
            Title = "title",
            Content = "content",
            DueAt = due,
            CreatedAt = _db.Now,
            UpdatedAt = _db.Now,
        };
        (RoomBoardItemRecord? saved, _) = await _store.CreateRoomBoardItemAsync(organization, item).ConfigureAwait(true);
        return saved!;
    }

    // One pass as the worker makes it.
    private async Task<List<MessageRecord>> PassAsync(OrganizationId organization)
    {
        List<MessageRecord> lines = [];
        foreach (DueReminder due in await _store.ListDueRemindersAsync(organization, _db.Now, after: null, 50).ConfigureAwait(true))
        {
            if (await _store.FireReminderAsync(organization, due, _db.Now).ConfigureAwait(true) is { } line)
            {
                lines.Add(line);
            }
        }

        return lines;
    }

    private Task SetAsync(RoomId room, MemberId member, string assignment)
        => _db.ExecAdminAsync($"UPDATE room_member SET {assignment} WHERE room_id = '{room.Value}' AND member_id = '{member.Value}'");

    private async Task<bool> IsFiredAsync(RoomBoardItemRecord item)
        => await _db.AdminScalarAsync<bool>("SELECT fired_at IS NOT NULL FROM room_board_item WHERE id = $1", item.Id.Value).ConfigureAwait(true);

    private Task<long> LinesAsync(RoomId room)
        => _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE room_id = $1 AND body = $2", room.Value, RoomSystemEventCodes.ReminderDue);

    private async Task<List<(Guid Organization, Guid Member, long Seq, short Reason)>> OutboxAsync()
    {
        List<object?[]> rows = await _db.AdminRowsAsync("SELECT organization_id, member_id, seq, reason FROM notification_outbox").ConfigureAwait(true);
        return [.. rows.Select(static r => ((Guid)r[0]!, (Guid)r[1]!, (long)r[2]!, (short)r[3]!)).OrderBy(static r => r.Item2)];
    }
}
