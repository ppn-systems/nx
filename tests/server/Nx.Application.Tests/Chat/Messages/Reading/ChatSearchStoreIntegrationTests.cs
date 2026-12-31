// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Nalix.Codec.Security.Hashing;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Reading;

/// <summary>
/// Real-PostgreSQL evidence for chat search: Vietnamese-aware prefix matching, keyset paging, tenant and membership isolation.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ChatSearchStoreIntegrationTests : IAsyncLifetime
{
    private const string Like = "\U0001F44D";

    private SendPathHarness _db = null!;
    private PostgresMessageSearchStore _search = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _search = new PostgresMessageSearchStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task Search_OrganizationBMember_CannotFindOrganizationAMessages_InRoomAndAllRooms()
    {
        (OrganizationId organizationA, List<MemberId> membersA, RoomId roomA) = await this.SeedAsync("isoa", 2).ConfigureAwait(true);
        (OrganizationId organizationB, List<MemberId> membersB, RoomId roomB) = await this.SeedAsync("isob", 2).ConfigureAwait(true);
        _ = await this.AppendAsync(organizationA, roomA, membersA[0], "Báo cáo quý").ConfigureAwait(true);
        _ = await this.AppendAsync(organizationB, roomB, membersB[0], "Báo cáo quý").ConfigureAwait(true);

        // Sanity: each organization sees only its own row.
        _ = Assert.Single(await _search.SearchMessagesAllRoomsAsync(organizationA, membersA[1], "bao cao", null, null, null, 50).ConfigureAwait(true));
        _ = Assert.Single(await _search.SearchMessagesAllRoomsAsync(organizationB, membersB[1], "bao cao", null, null, null, 50).ConfigureAwait(true));

        // Organization B caller pointing at organization A's room, and at organization A's identifiers in the all-rooms scope.
        Assert.Empty(await _search.SearchRoomMessagesAsync(organizationB, roomA, membersB[1], "bao cao", null, null, null, 50).ConfigureAwait(true));
        Assert.Empty(await _search.SearchRoomMessagesAsync(organizationB, roomA, membersA[1], "bao cao", null, null, null, 50).ConfigureAwait(true));
        Assert.Empty(await _search.SearchMessagesAllRoomsAsync(organizationB, membersA[1], "bao cao", null, null, null, 50).ConfigureAwait(true));

        IReadOnlyList<MessageRecord> organizationBRows = await _search.SearchMessagesAllRoomsAsync(organizationB, membersB[1], "bao cao", null, null, null, 50).ConfigureAwait(true);
        Assert.DoesNotContain(organizationBRows, m => m.OrganizationId == organizationA);

        // Forced RLS: a raw organization B session cannot read organization A's rows at all.
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_db.Runtime, organizationB).ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new("SELECT count(*) FROM message WHERE room_id = $1", session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(roomA.Value);
            long leaked = (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(true))!;
            Assert.Equal(0L, leaked);
        }
    }

    [Fact]
    public async Task SearchAllRooms_ReturnsOnlyRoomsWhereCallerIsMember()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("allm", 3).ConfigureAwait(true);
        RoomId shared = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], [members[0], members[1]]).ConfigureAwait(true);
        RoomId secret = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], [members[0], members[2]]).ConfigureAwait(true);
        _ = await this.AppendAsync(organization, shared, members[0], "kế hoạch chung").ConfigureAwait(true);
        _ = await this.AppendAsync(organization, secret, members[0], "kế hoạch bí mật").ConfigureAwait(true);

        IReadOnlyList<MessageRecord> forOne = await _search.SearchMessagesAllRoomsAsync(organization, members[1], "ke hoach", null, null, null, 50).ConfigureAwait(true);
        IReadOnlyList<MessageRecord> forTwo = await _search.SearchMessagesAllRoomsAsync(organization, members[2], "ke hoach", null, null, null, 50).ConfigureAwait(true);

        Assert.Equal([shared], [.. forOne.Select(static m => m.RoomId)]);
        Assert.Equal([secret], [.. forTwo.Select(static m => m.RoomId)]);
    }

    [Fact]
    public async Task Search_AfterLeavingRoom_AllRoomsExcludesThatRoom()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("leave", 2).ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "tạm biệt mọi người").ConfigureAwait(true);
        _ = Assert.Single(await _search.SearchMessagesAllRoomsAsync(organization, members[1], "tam biet", null, null, null, 50).ConfigureAwait(true));

        await _db.ExecAdminAsync($"DELETE FROM room_member WHERE room_id = '{room.Value}' AND member_id = '{members[1].Value}'").ConfigureAwait(true);

        Assert.Empty(await _search.SearchMessagesAllRoomsAsync(organization, members[1], "tam biet", null, null, null, 50).ConfigureAwait(true));
        Assert.Empty(await _search.SearchRoomMessagesAsync(organization, room, members[1], "tam biet", null, null, null, 50).ConfigureAwait(true));
    }

    [Fact]
    public async Task Search_UnaccentedQuery_MatchesAccentedBody()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("una", 2).ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "Nguyễn Văn Đạt").ConfigureAwait(true);

        _ = Assert.Single(await this.InRoomAsync(organization, room, members[1], "nguyen van dat").ConfigureAwait(true));
    }

    [Fact]
    public async Task Search_AccentedQuery_MatchesUnaccentedBody()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("acc", 2).ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "nguyen van dat").ConfigureAwait(true);

        _ = Assert.Single(await this.InRoomAsync(organization, room, members[1], "Nguyễn Văn Đạt").ConfigureAwait(true));
    }

    [Fact]
    public async Task Search_DStroke_MatchesD()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("dstr", 2).ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "Đạt").ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "Dat").ConfigureAwait(true);

        Assert.Equal(2, (await this.InRoomAsync(organization, room, members[1], "dat").ConfigureAwait(true)).Count);
        Assert.Equal(2, (await this.InRoomAsync(organization, room, members[1], "đạt").ConfigureAwait(true)).Count);
        Assert.Equal(2, (await this.InRoomAsync(organization, room, members[1], "ĐẠT").ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task Search_MixedCase_Matches()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("mix", 2).ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "Chào BUỔI Sáng").ConfigureAwait(true);

        _ = Assert.Single(await this.InRoomAsync(organization, room, members[1], "cHaO buoi SANG").ConfigureAwait(true));
    }

    [Fact]
    public async Task Search_NfdInput_MatchesNfcBody()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("nfd", 2).ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "Nguyễn Văn Đạt".Normalize(System.Text.NormalizationForm.FormC)).ConfigureAwait(true);

        _ = Assert.Single(await this.InRoomAsync(organization, room, members[1], "Nguye\u0302\u0303n").ConfigureAwait(true));
        _ = Assert.Single(await this.InRoomAsync(organization, room, members[1], "Nguyễn".Normalize(System.Text.NormalizationForm.FormD)).ConfigureAwait(true));
    }

    [Fact]
    public async Task Search_ToneMarkVariants_MatchSameSyllable()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("tone", 2).ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "hòa bình").ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "hoà thuận").ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "hoa hồng").ConfigureAwait(true);

        foreach (string query in new[] { "hòa", "hoà", "hoa" })
        {
            Assert.Equal(3, (await this.InRoomAsync(organization, room, members[1], query).ConfigureAwait(true)).Count);
        }
    }

    [Fact]
    public async Task Search_Prefix_FindsPartialWord()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("pref", 2).ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "Nguyễn Văn Đạt").ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "Xin chào cả nhà").ConfigureAwait(true);

        _ = Assert.Single(await this.InRoomAsync(organization, room, members[1], "nguy").ConfigureAwait(true));
        _ = Assert.Single(await this.InRoomAsync(organization, room, members[1], "chao").ConfigureAwait(true));
        _ = Assert.Single(await this.InRoomAsync(organization, room, members[1], "nguy van").ConfigureAwait(true));
        Assert.Empty(await this.InRoomAsync(organization, room, members[1], "nguy xyz").ConfigureAwait(true));
        _ = Assert.Single(await _search.SearchMessagesAllRoomsAsync(organization, members[1], "nguy", null, null, null, 50).ConfigureAwait(true));
    }

    [Fact]
    public async Task Search_PunctuationOnlyQuery_ReturnsEmpty()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("punc", 2).ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "hello world").ConfigureAwait(true);

        Assert.Empty(await this.InRoomAsync(organization, room, members[1], "!!! ... ???").ConfigureAwait(true));
        Assert.Empty(await _search.SearchMessagesAllRoomsAsync(organization, members[1], "&&", null, null, null, 50).ConfigureAwait(true));
        Assert.Empty(await _search.SearchMessagesAllRoomsAsync(organization, members[1], string.Empty, null, null, null, 50).ConfigureAwait(true));
    }

    [Fact]
    public async Task Search_TsqueryMetaCharacters_DoNotThrow()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("meta", 2).ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "a and b").ConfigureAwait(true);

        foreach (string query in new[] { "a & b", "'", ":*", "!", "(", ")", "\\", "a | b", "a <-> b", "a:*b", "\"quoted\"", "x'; DROP TABLE message; --" })
        {
            _ = await this.InRoomAsync(organization, room, members[1], query).ConfigureAwait(true);
            _ = await _search.SearchMessagesAllRoomsAsync(organization, members[1], query, null, null, null, 50).ConfigureAwait(true);
        }

        _ = Assert.Single(await this.InRoomAsync(organization, room, members[1], "a & b").ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE room_id = $1", room.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task Search_KeysetPaging_ReturnsEveryRowOnce_NoDuplicatesOrGaps()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("page", 2).ConfigureAwait(true);
        for (int i = 0; i < 120; i++)
        {
            _ = await this.AppendAsync(organization, room, members[0], $"nguyen report {i}").ConfigureAwait(true);
        }

        // Collide timestamps: 120 rows share only 12 distinct millisecond values (10 rows per millisecond).
        await _db.ExecAdminAsync(
            $"""
            UPDATE message m SET created_at = timestamptz '2026-01-01 00:00:00+00' + (((m.seq - 1) / 10) * interval '1 millisecond') + ((m.seq % 10) * interval '1 microsecond')
            WHERE m.room_id = '{room.Value}'
            """).ConfigureAwait(true);

        foreach (bool allRooms in new[] { false, true })
        {
            List<MessageRecord> collected = [];
            SearchCursor? cursor = null;
            for (int guard = 0; guard < 10; guard++)
            {
                IReadOnlyList<MessageRecord> page = allRooms
                    ? await _search.SearchMessagesAllRoomsAsync(organization, members[1], "nguyen", null, null, null, 50, cursor).ConfigureAwait(true)
                    : await _search.SearchRoomMessagesAsync(organization, room, members[1], "nguyen", null, null, null, 50, cursor).ConfigureAwait(true);
                if (page.Count == 0)
                {
                    break;
                }

                collected.AddRange(page);
                MessageRecord last = page[^1];
                cursor = new SearchCursor(
                    DateTimeOffset.FromUnixTimeMilliseconds(last.CreatedAt.ToUnixTimeMilliseconds()),
                    last.Id);
            }

            Assert.Equal(120, collected.Count);
            Assert.Equal(120, collected.Select(static m => m.Id).Distinct().Count());
            List<(long Ms, Guid Id)> keys = [.. collected.Select(static m => (m.CreatedAt.ToUnixTimeMilliseconds(), m.Id.Value))];
            Assert.Equal([.. keys.OrderByDescending(static k => k.Ms).ThenByDescending(static k => k.Id)], keys);
        }
    }

    [Fact]
    public async Task Search_ClearedAndExpired_StillHiddenInAllRooms()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("hid", 2).ConfigureAwait(true);
        for (int i = 1; i <= 6; i++)
        {
            _ = await this.AppendAsync(organization, room, members[0], $"quarterly report {i}").ConfigureAwait(true);
        }

        await _db.ExecAdminAsync($"UPDATE room_member SET cleared_before_seq = 3 WHERE room_id = '{room.Value}' AND member_id = '{members[1].Value}'").ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE message SET expires_at = now() - interval '1 minute' WHERE room_id = '{room.Value}' AND seq = 5").ConfigureAwait(true);

        IReadOnlyList<MessageRecord> cleared = await _search.SearchMessagesAllRoomsAsync(organization, members[1], "report", null, null, null, 50).ConfigureAwait(true);
        IReadOnlyList<MessageRecord> full = await _search.SearchMessagesAllRoomsAsync(organization, members[0], "report", null, null, null, 50).ConfigureAwait(true);

        Assert.Equal([4L, 6L], [.. cleared.Select(static m => m.RoomSeq).Order()]);
        Assert.Equal([1L, 2L, 3L, 4L, 6L], [.. full.Select(static m => m.RoomSeq).Order()]);
    }

    [Fact]
    public async Task Search_RecalledMessage_NeverReturned()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("rec", 2).ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "secret plan").ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "secret garden").ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE message SET recalled_at = now() WHERE room_id = '{room.Value}' AND seq = 1").ConfigureAwait(true);

        IReadOnlyList<MessageRecord> inRoom = await this.InRoomAsync(organization, room, members[1], "secret").ConfigureAwait(true);
        IReadOnlyList<MessageRecord> all = await _search.SearchMessagesAllRoomsAsync(organization, members[1], "secret", null, null, null, 50).ConfigureAwait(true);

        Assert.Equal([2L], [.. inRoom.Select(static m => m.RoomSeq)]);
        Assert.Equal([2L], [.. all.Select(static m => m.RoomSeq)]);
    }

    [Fact]
    public async Task Search_FileNameQuery_TreatsLikeWildcardsLiterally()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("like", 2).ConfigureAwait(true);
        MessageRecord a = await this.AppendAsync(organization, room, members[0], "tai lieu a").ConfigureAwait(true);
        MessageRecord b = await this.AppendAsync(organization, room, members[0], "tai lieu b").ConfigureAwait(true);
        _ = await _db.AdminScalarAsync<long>("UPDATE message SET attachment_file_name = $1 WHERE id = $2 RETURNING 1::bigint", "bao_cao 100%.pdf", a.Id.Value).ConfigureAwait(true);
        _ = await _db.AdminScalarAsync<long>("UPDATE message SET attachment_file_name = $1 WHERE id = $2 RETURNING 1::bigint", "baoXcao 1000.pdf", b.Id.Value).ConfigureAwait(true);

        MessageRecord only = Assert.Single(await this.InRoomAsync(organization, room, members[1], "bao_cao").ConfigureAwait(true));
        Assert.Equal(a.Id, only.Id);
        only = Assert.Single(await this.InRoomAsync(organization, room, members[1], "100%").ConfigureAwait(true));
        Assert.Equal(a.Id, only.Id);
        only = Assert.Single(await this.InRoomAsync(organization, room, members[1], "%").ConfigureAwait(true));
        Assert.Equal(a.Id, only.Id);
        Assert.Empty(await this.InRoomAsync(organization, room, members[1], "z%").ConfigureAwait(true));
        Assert.Empty(await this.InRoomAsync(organization, room, members[1], "\\").ConfigureAwait(true));
    }

    [Fact]
    public async Task SearchAllRooms_AttachesMentionsAcrossRooms_InOneBatch()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("mnt", 3).ConfigureAwait(true);
        RoomId room1 = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        RoomId room2 = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        MessageRecord m1 = await this.AppendAsync(organization, room1, members[0], "hop khan").ConfigureAwait(true);
        MessageRecord m2 = await this.AppendAsync(organization, room2, members[0], "hop gap").ConfigureAwait(true);
        MessageRecord m3 = await this.AppendAsync(organization, room2, members[0], "hop xong").ConfigureAwait(true);
        foreach ((RoomId r, long seq, MemberId who) in new[] { (room1, m1.RoomSeq, members[1]), (room2, m2.RoomSeq, members[1]), (room2, m2.RoomSeq, members[2]) })
        {
            _ = await _db.AdminScalarAsync<long>(
                "INSERT INTO message_mention (organization_id, room_id, seq, member_id, created_at) VALUES ($1, $2, $3, $4, now()) RETURNING 1::bigint",
                organization.Value,
                r.Value,
                seq,
                who.Value).ConfigureAwait(true);
        }

        IReadOnlyList<MessageRecord> hits = await _search.SearchMessagesAllRoomsAsync(organization, members[1], "hop", null, null, null, 50).ConfigureAwait(true);

        Assert.Equal(3, hits.Count);
        _ = Assert.Single(hits.Single(h => h.Id == m1.Id).MentionIds!);
        Assert.Equal(2, hits.Single(h => h.Id == m2.Id).MentionIds!.Count);
        Assert.True(hits.Single(h => h.Id == m3.Id).MentionIds is null or { Count: 0 });
    }

    [Fact]
    public async Task SearchRoomMessages_ReturnsReactionChips_ReactedByMeForSearcherOnly()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("rxs1", 3).ConfigureAwait(true);
        MessageRecord hit = await this.AppendAsync(organization, room, members[0], "bao cao thang").ConfigureAwait(true);
        await this.ReactAsync(organization, room, hit.Id, members[1], 1).ConfigureAwait(true);
        await this.ReactAsync(organization, room, hit.Id, members[2], 2).ConfigureAwait(true);

        MessageReactionSummary asFirst = Assert.Single(Assert.Single(await this.InRoomAsync(organization, room, members[1], "bao cao").ConfigureAwait(true)).Reactions);
        MessageReactionSummary asSecond = Assert.Single(Assert.Single(await this.InRoomAsync(organization, room, members[2], "bao cao").ConfigureAwait(true)).Reactions);
        MessageReactionSummary asAuthor = Assert.Single(Assert.Single(await this.InRoomAsync(organization, room, members[0], "bao cao").ConfigureAwait(true)).Reactions);

        Assert.Equal(2, asFirst.Count);
        Assert.Equal([members[1], members[2]], [.. asFirst.ReactorIds]);
        Assert.True(asFirst.ReactedByMe);
        Assert.True(asSecond.ReactedByMe);
        Assert.False(asAuthor.ReactedByMe);
        Assert.Equal([members[1], members[2]], [.. asAuthor.ReactorIds]);
    }

    [Fact]
    public async Task SearchMessagesAllRooms_ReturnsChipsForHitsInDifferentRooms()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("rxs2", 3).ConfigureAwait(true);
        RoomId room1 = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        RoomId room2 = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        MessageRecord m1 = await this.AppendAsync(organization, room1, members[0], "hop khan").ConfigureAwait(true);
        MessageRecord m2 = await this.AppendAsync(organization, room2, members[0], "hop gap").ConfigureAwait(true);
        await this.ReactAsync(organization, room1, m1.Id, members[1], 1).ConfigureAwait(true);
        await this.ReactAsync(organization, room2, m2.Id, members[2], 2).ConfigureAwait(true);

        IReadOnlyList<MessageRecord> hits = await _search.SearchMessagesAllRoomsAsync(organization, members[1], "hop", null, null, null, 50).ConfigureAwait(true);

        MessageReactionSummary chip1 = Assert.Single(hits.Single(h => h.Id == m1.Id).Reactions);
        MessageReactionSummary chip2 = Assert.Single(hits.Single(h => h.Id == m2.Id).Reactions);
        Assert.Equal([members[1]], [.. chip1.ReactorIds]);
        Assert.True(chip1.ReactedByMe);
        Assert.Equal([members[2]], [.. chip2.ReactorIds]);
        Assert.False(chip2.ReactedByMe);
    }

    [Fact]
    public async Task SearchMessages_ReactorIdsAreCappedAtOneHundredPerChip()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("rxs3", 102).ConfigureAwait(true);
        MessageRecord hit = await this.AppendAsync(organization, room, members[0], "tin lon").ConfigureAwait(true);
        await _db.ExecAdminAsync(
            $"""
            INSERT INTO message_reaction (organization_id, room_id, message_id, member_id, emoji, created_at)
            SELECT '{organization.Value}', '{room.Value}', '{hit.Id.Value}', member_id, '{Like}', now() + (row_number() OVER ())::int * interval '1 second'
            FROM room_member WHERE room_id = '{room.Value}' AND member_id <> '{members[0].Value}';
            """).ConfigureAwait(true);

        MessageReactionSummary inRoom = Assert.Single(Assert.Single(await this.InRoomAsync(organization, room, members[1], "tin lon").ConfigureAwait(true)).Reactions);
        MessageReactionSummary allRooms = Assert.Single(Assert.Single(await _search.SearchMessagesAllRoomsAsync(organization, members[1], "tin lon", null, null, null, 50).ConfigureAwait(true)).Reactions);

        Assert.Equal(101, inRoom.Count);
        Assert.Equal(ReactionEmoji.MaxReactorIds, inRoom.ReactorIds.Count);
        Assert.Equal(101, allRooms.Count);
        Assert.Equal(ReactionEmoji.MaxReactorIds, allRooms.ReactorIds.Count);
    }

    [Fact]
    public async Task SearchMessages_MessageWithoutReactions_HasEmptyChips_AndRecalledHitsStayExcluded()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("rxs4", 2).ConfigureAwait(true);
        MessageRecord plain = await this.AppendAsync(organization, room, members[0], "ke hoach xanh").ConfigureAwait(true);
        MessageRecord recalled = await this.AppendAsync(organization, room, members[0], "ke hoach do").ConfigureAwait(true);
        await this.ReactAsync(organization, room, recalled.Id, members[1], 1).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE message SET recalled_at = now() WHERE id = '{recalled.Id.Value}'").ConfigureAwait(true);

        MessageRecord only = Assert.Single(await this.InRoomAsync(organization, room, members[1], "ke hoach").ConfigureAwait(true));
        Assert.Equal(plain.Id, only.Id);
        Assert.Empty(only.Reactions);
        MessageRecord allRooms = Assert.Single(await _search.SearchMessagesAllRoomsAsync(organization, members[1], "ke hoach", null, null, null, 50).ConfigureAwait(true));
        Assert.Equal(plain.Id, allRooms.Id);
        Assert.Empty(allRooms.Reactions);
    }

    [Fact]
    public async Task Search_NumbersAddressesAndAccentedWordsWithDigits_AreFoundInBothScopes()
    {
        await this.AssertFoundAsync(
            "found",
            true,
            [
                ("gọi 0912-345-678 nhé", "0912-345-678"),
                ("giá 1.500.000 đồng", "1.500.000"),
                ("hạn 24/12", "24/12"),
                ("bản v1.2.3 đã ra", "1.2.3"),
                ("bản v1.2.3 đã ra", "v1.2.3"),
                ("thư an.nguyen@example.test", "an.nguyen@example.test"),
                ("ca COVID-19 mới", "covid-19"),
                ("gửi e-mail", "e-mail"),

                ("số 0912.345.678", "0912345678"),
                ("số 0912345678", "0912 345 678"),
                ("số 0912345678", "0912 - 345 - 678"),
                ("số 0912345678", "0912 345"),
                ("số 0912 345 678", "0912-345-678"),
                ("số +84912345678", "+84 912 345 678"),
                ("giá 1.500.000", "1500000"),
                ("số 0912\u2013345\u2013678", "0912345678"),
                ("số 0912345678", "0912\u2013345\u2013678"),

                ("lên tầng3", "tầng3"),
                ("lên tầng3", "tang3"),
                ("lên tang3", "tầng3"),
                ("giờ họp2", "hop2"),
                ("Lớp10Đ nghỉ", "lop10d"),

                ("xem bao-cao_thang.pdf", "thang.pdf"),
                ("xem bao-cao_thang.pdf", "cao"),
                ("mở https://intranet.example.test/tai-lieu", "intranet.example.test"),
                ("mở https://intranet.example.test/tai-lieu", "example"),
                ("thư an.nguyen@example.test", "nguyen"),
                ("thư an.nguyen@example.test", "example.te"),
                ("gọi 0912345678", "gọi 0912-345-678"),
                ("số 0912345678 của lan", "số 0912.345.678"),
                ("giá 1500000 đồng", "giá 1.500.000"),
                ("nghỉ 2412", "nghỉ 24/12"),
                ("mật khẩu wifi mới", "wi-fi"),
                ("gửi email cho tôi", "e-mail"),
                ("văn phòng TPHCM", "TP.HCM"),
                ("tôi dont biết", "don't"),
                ("lớp 10a1 nghỉ", "10-a1"),
                ("tiếng Việt", "Vi\u200Bệt"),
                ("giá 1,500,000", "1500000"),
                ("số 0912345678", "0912 / 345, 678"),
            ]).ConfigureAwait(true);
    }

    // Parts in the wrong order or apart, also across the two indexed vectors; only the last part of a word is a prefix.
    [Fact]
    public async Task Search_PartsOfOneWord_MustFollowEachOther()
    {
        await this.AssertFoundAsync(
            "apart",
            false,
            [
                ("covid tăng thêm 19 ca", "covid-19"),
                ("19 người mắc covid", "covid-19"),
                ("ca COVID-19 mới", "cov-19"),
                ("ca COVID-19 mới", "covid-19 khác"),
                ("gọi 678 rồi 0912", "0912-678"),
            ]).ConfigureAwait(true);
    }

    [Fact]
    public async Task Search_QueryWithoutLetterOrDigit_AnswersNoRowsAndThrowsNothing()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("sym", 2).ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "a & b | c ! ( ) : * ' \\ < 0912 \U0001F600").ConfigureAwait(true);

        foreach (string query in new[] { "&", "|", "!", "(", ")", ":", "*", "'", "\\", "<", "<->", "& | ! ( ) : * ' \\ <", "\U0001F600", "- . , /", "+" })
        {
            Assert.Empty(await this.InRoomAsync(organization, room, members[1], query).ConfigureAwait(true));
            Assert.Empty(await _search.SearchMessagesAllRoomsAsync(organization, members[1], query, null, null, null, 50).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Search_OddQueriesUpToTheLengthBound_ThrowNothing()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedAsync("long", 2).ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0], "a and b").ConfigureAwait(true);

        foreach (string unit in new[] { "a-", "1-", "ab.", "1e5.", "x'", "(a)", "é\u200B", "\U0001F600-", "a & " })
        {
            string query = string.Concat(Enumerable.Repeat(unit, ChatDomainPolicy.MaxSearchQueryLength))[..ChatDomainPolicy.MaxSearchQueryLength];
            _ = await this.InRoomAsync(organization, room, members[1], query).ConfigureAwait(true);
            _ = await _search.SearchMessagesAllRoomsAsync(organization, members[1], query, null, null, null, 50).ConfigureAwait(true);
        }
    }

    // One room and one searcher per case, so that the all-rooms scope sees only the body of the case.
    private async Task AssertFoundAsync(string slug, bool found, (string Body, string Query)[] cases)
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync(slug, cases.Length + 1).ConfigureAwait(true);
        List<string> wrong = [];
        for (int i = 0; i < cases.Length; i++)
        {
            (string body, string query) = cases[i];
            MemberId searcher = members[i + 1];
            RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], [members[0], searcher]).ConfigureAwait(true);
            _ = await this.AppendAsync(organization, room, members[0], body).ConfigureAwait(true);

            int inRoom = (await this.InRoomAsync(organization, room, searcher, query).ConfigureAwait(true)).Count;
            int allRooms = (await _search.SearchMessagesAllRoomsAsync(organization, searcher, query, null, null, null, 50).ConfigureAwait(true)).Count;
            int expected = found ? 1 : 0;
            if (inRoom != expected || allRooms != expected)
            {
                wrong.Add($"'{query}' in '{body}': room {inRoom}, all rooms {allRooms}");
            }
        }

        Assert.Empty(wrong);
    }

    private Task ReactAsync(OrganizationId organization, RoomId room, MessageId message, MemberId member, int secondsAgo)
        => _db.ExecAdminAsync(
            $"INSERT INTO message_reaction (organization_id, room_id, message_id, member_id, emoji, created_at) VALUES ('{organization.Value}', '{room.Value}', '{message.Value}', '{member.Value}', '{Like}', now() - interval '{10 - secondsAgo} seconds')");

    private async Task<(OrganizationId Organization, List<MemberId> Members, RoomId Room)> SeedAsync(string slug, int members)
    {
        (OrganizationId organization, List<MemberId> ids) = await _db.SeedOrganizationAsync(slug, members).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, ids[0], ids).ConfigureAwait(true);
        return (organization, ids, room);
    }

    private async Task<MessageRecord> AppendAsync(OrganizationId organization, RoomId room, MemberId sender, string body)
    {
        ChatStoreAppendResult result = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, sender, body: body)).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, result.Status);
        return result.Message!;
    }

    private Task<IReadOnlyList<MessageRecord>> InRoomAsync(OrganizationId organization, RoomId room, MemberId member, string query)
        => _search.SearchRoomMessagesAsync(organization, room, member, query, null, null, null, 50);
}

/// <summary>Migration 0051 rewrites the search column of the messages a database already holds.</summary>
[Trait("Category", "Integration")]
public sealed class MessageSearchTextMigrationIntegrationTests : IAsyncLifetime
{
    private const string ScriptResourcePrefix = "Nx.Infrastructure.Migrations.Scripts.";

    private static readonly OrganizationId s_organization = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));
    private static readonly MemberId s_member = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    private static readonly RoomId s_room = new(Guid.Parse("33333333-3333-3333-3333-333333333333"));

    private readonly PostgresTestDatabase _postgres = new(empty: true);

    private NpgsqlDataSource _dataSource = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _dataSource = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
    }

    public async Task DisposeAsync()
    {
        await _dataSource.DisposeAsync().ConfigureAwait(false);
        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task Upgrade_WithStoredMessages_FindsThemAfterwards()
    {
        await this.ApplyScriptsBeforeAsync("0051_").ConfigureAwait(true);
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES ('{s_organization.Value}', 'search-text', 'Search text', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status)
            VALUES ('{s_organization.Value}', '{s_member.Value}', 'Member', 1, 1);
            INSERT INTO room (organization_id, id, kind, name, created_by)
            VALUES ('{s_organization.Value}', '{s_room.Value}', 2, 'General', '{s_member.Value}');
            INSERT INTO room_member (organization_id, room_id, member_id) VALUES ('{s_organization.Value}', '{s_room.Value}', '{s_member.Value}');
            INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body)
            VALUES ('{s_organization.Value}', gen_random_uuid(), '{s_room.Value}', 1, 1, '{s_member.Value}', 0, 'lên tầng3 gọi 0912.345.678');
            INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body)
            VALUES ('{s_organization.Value}', gen_random_uuid(), '{s_room.Value}', 2, 2, '{s_member.Value}', 0, NULL);
            """).ConfigureAwait(true);

        await SqlMigrationRunner.MigrateAsync(_dataSource).ConfigureAwait(true);

        PostgresMessageSearchStore search = new(_dataSource);
        foreach (string query in new[] { "tang3", "0912345678" })
        {
            MessageRecord hit = Assert.Single(await search.SearchRoomMessagesAsync(s_organization, s_room, s_member, query, null, null, null, 50).ConfigureAwait(true));
            Assert.Equal(1L, hit.RoomSeq);
        }
    }

    private async Task ApplyScriptsBeforeAsync(string versionPrefix)
    {
        Assembly assembly = typeof(SqlMigrationRunner).Assembly;
        string[] names =
        [
            .. assembly.GetManifestResourceNames()
                .Where(n => n.StartsWith(ScriptResourcePrefix, StringComparison.Ordinal) && string.CompareOrdinal(n[ScriptResourcePrefix.Length..], versionPrefix) < 0)
                .OrderBy(static n => n, StringComparer.Ordinal),
        ];

        await this.ExecAsync("CREATE TABLE schema_migrations (version text PRIMARY KEY, checksum bytea NOT NULL, applied_at timestamptz NOT NULL DEFAULT now());").ConfigureAwait(false);
        foreach (string name in names)
        {
            using Stream stream = assembly.GetManifestResourceStream(name)!;
            using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string sql = await reader.ReadToEndAsync().ConfigureAwait(false);
            await this.ExecAsync(sql).ConfigureAwait(false);

            NpgsqlCommand record = _dataSource.CreateCommand("INSERT INTO schema_migrations (version, checksum) VALUES ($1, $2);");
            await using (record.ConfigureAwait(false))
            {
                _ = record.Parameters.AddWithValue(name[ScriptResourcePrefix.Length..]);
                _ = record.Parameters.AddWithValue(Keccak256.HashData(Encoding.UTF8.GetBytes(sql)));
                _ = await record.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand cmd = _dataSource.CreateCommand(sql);
        _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }
}
