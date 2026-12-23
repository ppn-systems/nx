// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>What a room sync tells a member it no longer sees, and what a clear does to the mention badge.</summary>
[Trait("Category", "Integration")]
public sealed class MessageHiddenSyncStoreIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;
    private PostgresRoomPreferenceStore _preferences = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _preferences = new PostgresRoomPreferenceStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task Sync_NamesClearedSequenceAndHiddenIds_OfTheCallerOnly()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("gone", 2).ConfigureAwait(true);
        (OrganizationId otherOrganization, List<MemberId> others) = await _db.SeedOrganizationAsync("goneo", 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        List<MessageId> sent = [];
        for (int i = 0; i < 5; i++)
        {
            sent.Add((await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0])).ConfigureAwait(true)).Message!.Id);
        }

        Assert.Equal(HistoryHideOutcome.Changed, await _preferences.ClearRoomHistoryAsync(organization, room, members[1], 2).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.Unchanged, await _preferences.ClearRoomHistoryAsync(organization, room, members[1], 2).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.Changed, await _preferences.HideMessageForMemberAsync(organization, room, members[1], sent[3], _db.Now).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.Unchanged, await _preferences.HideMessageForMemberAsync(organization, room, members[1], sent[3], _db.Now).ConfigureAwait(true));

        // Nothing changed since the last message, so the answer carries no row, only what is gone.
        RoomDelta mine = await _db.Timeline.SyncRoomDeltaAsync(organization, room, members[1], 5, 50, lowestHeldSeq: 1).ConfigureAwait(true);
        Assert.Empty(mine.Messages);
        Assert.Equal(2L, mine.ClearedUpToSeq);
        Assert.Equal([sent[3].Value], mine.HiddenMessageIds);

        // Ids below what the client holds, or for a client that holds nothing, are left out.
        Assert.Empty((await _db.Timeline.SyncRoomDeltaAsync(organization, room, members[1], 5, 50, lowestHeldSeq: 5).ConfigureAwait(true)).HiddenMessageIds);
        Assert.Empty((await _db.Timeline.SyncRoomDeltaAsync(organization, room, members[1], 5, 50).ConfigureAwait(true)).HiddenMessageIds);

        RoomDelta other = await _db.Timeline.SyncRoomDeltaAsync(organization, room, members[0], 0, 50, lowestHeldSeq: 1).ConfigureAwait(true);
        Assert.Equal(5, other.Messages.Count);
        Assert.Equal(0L, other.ClearedUpToSeq);
        Assert.Empty(other.HiddenMessageIds);

        RoomDelta foreign = await _db.Timeline.SyncRoomDeltaAsync(otherOrganization, room, others[0], 0, 50, lowestHeldSeq: 1).ConfigureAwait(true);
        Assert.Empty(foreign.Messages);
        Assert.Equal(0L, foreign.ClearedUpToSeq);
        Assert.Empty(foreign.HiddenMessageIds);
        RoomDelta sameIdElsewhere = await _db.Timeline.SyncRoomDeltaAsync(otherOrganization, room, members[1], 0, 50, lowestHeldSeq: 1).ConfigureAwait(true);
        Assert.Empty(sameIdElsewhere.HiddenMessageIds);
        Assert.Equal(0L, sameIdElsewhere.ClearedUpToSeq);
    }

    [Theory]
    [InlineData(SyncRoomReply.MaxHiddenMessageIds, false)]
    [InlineData(SyncRoomReply.MaxHiddenMessageIds + 1, true)]
    public async Task Sync_MoreHiddenIdsThanOneReplyCarries_ReplacesTheCopy(int hidden, bool replaces)
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("bound", 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        await this.FillAsync(organization, room, members[0], 10_000, hidden).ConfigureAwait(true);

        RoomDelta delta = await _db.Timeline.SyncRoomDeltaAsync(organization, room, members[0], 10_000, 50, lowestHeldSeq: 1).ConfigureAwait(true);

        Assert.Equal(replaces, delta.Limited);
        Assert.Equal(replaces ? 0 : hidden, delta.HiddenMessageIds.Count);
        Assert.Equal(replaces ? 50 : 0, delta.Messages.Count);
    }

    [Fact]
    public async Task Sync_ReadsTheHiddenIdsThroughAnIndex()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("plan", 20).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        await this.FillAsync(organization, room, members[0], 10_000, 1_000).ConfigureAwait(true);
        // Other members' hidden rows, so that the member's own are a small part of the table.
        foreach (MemberId other in members.Skip(1))
        {
            await this.HideAsync(organization, room, other, 10_000, 1_000).ConfigureAwait(true);
        }

        await _db.ExecAdminAsync("ANALYZE message; ANALYZE message_hidden; ANALYZE room_member;").ConfigureAwait(true);

        List<object?[]> rows = await _db.AdminRowsAsync(
            "EXPLAIN " + RoomTimelineSql.SyncRoomDelta,
            organization.Value,
            room.Value,
            10_000L,
            201L,
            members[0].Value,
            1L,
            (long)SyncRoomReply.MaxHiddenMessageIds + 1).ConfigureAwait(true);
        string plan = string.Join('\n', rows.Select(static r => (string)r[0]!));

        // Neither table is read whole, neither for the hidden ids nor for the changed rows.
        Assert.DoesNotContain("Seq Scan on message", plan, StringComparison.Ordinal);
        Assert.Contains("message_hidden_pkey", plan, StringComparison.Ordinal);
        Assert.Contains("Limit", plan, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Clear_RecountsTheMentionsAboveTheClearedSequence()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("ment", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        for (int i = 0; i < 3; i++)
        {
            _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], mentions: [members[1]])).ConfigureAwait(true);
        }

        Assert.Equal(3, await this.MentionCountAsync(members[1]).ConfigureAwait(true));

        _ = await _preferences.ClearRoomHistoryAsync(organization, room, members[1], 2).ConfigureAwait(true);
        Assert.Equal(1, await this.MentionCountAsync(members[1]).ConfigureAwait(true));

        _ = await _preferences.ClearRoomHistoryAsync(organization, room, members[1], 3).ConfigureAwait(true);
        Assert.Equal(0, await this.MentionCountAsync(members[1]).ConfigureAwait(true));
    }

    private Task<int> MentionCountAsync(MemberId member)
        => _db.AdminScalarAsync<int>("SELECT mention_count FROM room_member WHERE member_id = $1", member.Value);

    // Messages 1..messages, of which the member hid the newest `hidden` below the last fifty.
    private async Task FillAsync(OrganizationId organization, RoomId room, MemberId member, int messages, int hidden)
    {
        _ = await _db.AdminScalarAsync<long>(
            """
            WITH filled AS (
                INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body, mention_all, created_at)
                SELECT $1, gen_random_uuid(), $2, s, s, $3, 0, 'x', false, now()
                FROM generate_series(1, $4) AS s
                RETURNING 1
            )
            SELECT count(*) FROM filled
            """,
            organization.Value,
            room.Value,
            member.Value,
            messages).ConfigureAwait(false);
        await this.HideAsync(organization, room, member, messages, hidden).ConfigureAwait(false);
    }

    private async Task HideAsync(OrganizationId organization, RoomId room, MemberId member, int messages, int hidden)
    {
        _ = await _db.AdminScalarAsync<long>(
            """
            WITH hid AS (
                INSERT INTO message_hidden (organization_id, room_id, message_id, member_id, hidden_at)
                SELECT organization_id, room_id, id, $3, now() FROM message
                WHERE organization_id = $1 AND room_id = $2 AND seq <= $4
                ORDER BY seq DESC
                LIMIT $5
                RETURNING 1
            )
            SELECT count(*) FROM hid
            """,
            organization.Value,
            room.Value,
            member.Value,
            messages - 50,
            hidden).ConfigureAwait(false);
    }
}
