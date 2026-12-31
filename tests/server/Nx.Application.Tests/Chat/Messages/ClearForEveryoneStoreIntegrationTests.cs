// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Persistence.Retention;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages;

/// <summary>Clearing a group's history for every member, against PostgreSQL as the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class ClearForEveryoneStoreIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(30);

    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync().ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task RaisesEveryMemberAndTheFloor_LowersNobody_AndLeavesWhatIsAbove()
    {
        Scene s = await this.SeedAsync().ConfigureAwait(true);
        _ = await this.SendAsync(s, s.Owner, [s.Member]).ConfigureAwait(true);
        _ = await this.SendAsync(s, s.Owner, [s.Member]).ConfigureAwait(true);
        _ = await this.SendAsync(s, s.Owner, [s.Member]).ConfigureAwait(true);
        // One member already cleared further than the caller saw.
        await _db.ExecAdminAsync($"UPDATE room_member SET cleared_before_seq = 3 WHERE room_id = '{s.Room.Value}' AND member_id = '{s.Other.Value}'").ConfigureAwait(true);

        ClearedForEveryone cleared = await this.ClearAsync(s, s.Owner, OrganizationRole.Member, upTo: 2).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, cleared.Status);
        Assert.Equal(new[] { s.Owner, s.Member, s.Other }.OrderBy(static m => m.Value), cleared.Members.OrderBy(static m => m.Value));
        Assert.Equal(2L, await this.ClearedAsync(s, s.Owner).ConfigureAwait(true));
        Assert.Equal(2L, await this.ClearedAsync(s, s.Member).ConfigureAwait(true));
        Assert.Equal(3L, await this.ClearedAsync(s, s.Other).ConfigureAwait(true));
        Assert.Equal(2L, await this.FloorAsync(s.Room).ConfigureAwait(true));
        Assert.Equal((4L, MessageKind.System, RoomSystemEventCodes.HistoryCleared, s.Owner), (cleared.Event!.RoomSeq, cleared.Event.Kind, cleared.Event.Body, cleared.Event.SenderId));
        long[] seen = await this.SeenAsync(s, s.Member).ConfigureAwait(true);
        Assert.Equal([3L, 4L], seen);
        RoomSummaryRecord summary = await this.SummaryAsync(s, s.Member).ConfigureAwait(true);
        Assert.Equal((1, 1), (summary.UnreadCountCapped, summary.MentionCount));
        // The messages stay for the purge and for an overseer.
        Assert.Equal(3L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE room_id = $1 AND kind = 0 AND body IS NOT NULL", s.Room.Value).ConfigureAwait(true));

        // A lower position afterwards changes nothing and writes nothing.
        ClearedForEveryone again = await this.ClearAsync(s, s.Owner, OrganizationRole.Member, upTo: 1).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, null), (again.Status, again.Event));
        Assert.Equal(2L, await this.FloorAsync(s.Room).ConfigureAwait(true));
        Assert.Equal(2L, await this.ClearedAsync(s, s.Member).ConfigureAwait(true));
        Assert.Equal(4L, await this.LastSeqAsync(s.Room).ConfigureAwait(true));
        Assert.Equal(1L, await this.AuditRowsAsync(s, AuditAction.RoomHistoryClearedForEveryone).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFloorRaisedByAddingAMember_ErasesNothing_AndAClearErasesOnlyWhatWasCleared(bool everybodyLeft)
    {
        Scene s = await this.SeedAsync().ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET kind = {(short)RoomKind.PrivateChannel}, allow_new_member_history = {!everybodyLeft} WHERE id = '{s.Room.Value}'").ConfigureAwait(true);
        _ = await this.SendAsync(s, s.Owner).ConfigureAwait(true);
        await this.AddAndRaiseAsync(s).ConfigureAwait(true);
        PostgresRetentionStore retention = new(_db.Runtime);
        if (everybodyLeft)
        {
            await _db.ExecAdminAsync($"DELETE FROM room_member WHERE room_id = '{s.Room.Value}'").ConfigureAwait(true);
        }

        Assert.Equal(1L, await this.FloorAsync(s.Room).ConfigureAwait(true));
        Assert.Empty(await retention.ListClearedHistoryRoomsAsync(s.Organization, 10).ConfigureAwait(true));
        TombstoneBatchResult nothing = await retention.TombstoneClearedMessagesAsync(s.Organization, s.Room, 0, 1, _db.Now, 100).ConfigureAwait(true);
        Assert.Equal(0, nothing.MessagesTombstoned);
    }

    [Fact]
    public async Task AClearBelowAFloorAlreadyRaised_IsRecorded_AndOnlyWhatItClearedMayBeErased()
    {
        Scene s = await this.SeedAsync().ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET kind = {(short)RoomKind.PrivateChannel}, allow_new_member_history = true WHERE id = '{s.Room.Value}'").ConfigureAwait(true);
        _ = await this.SendAsync(s, s.Owner).ConfigureAwait(true);
        _ = await this.ClearAsync(s, s.Owner, OrganizationRole.Member, upTo: 1).ConfigureAwait(true);
        _ = await this.SendAsync(s, s.Owner).ConfigureAwait(true);
        await this.AddAndRaiseAsync(s).ConfigureAwait(true);
        PostgresRetentionStore retention = new(_db.Runtime);

        ClearedHistoryRoom room = Assert.Single(await retention.ListClearedHistoryRoomsAsync(s.Organization, 10).ConfigureAwait(true));

        Assert.Equal(1L, room.ErasableUpToSeq);
        await _db.ExecAdminAsync($"UPDATE room SET legal_hold = true WHERE id = '{s.Room.Value}'").ConfigureAwait(true);
        Assert.Empty(await retention.ListClearedHistoryRoomsAsync(s.Organization, 10).ConfigureAwait(true));
        TombstoneBatchResult held = await retention.TombstoneClearedMessagesAsync(s.Organization, s.Room, 0, 1, _db.Now, 100).ConfigureAwait(true);
        Assert.Equal(0, held.MessagesTombstoned);

        // The floor already stands above the position: the clear still counts, and says so.
        await _db.ExecAdminAsync($"UPDATE room SET legal_hold = false, history_floor_seq = last_seq WHERE id = '{s.Room.Value}'; UPDATE room_member SET cleared_before_seq = (SELECT last_seq FROM room WHERE id = room_member.room_id) WHERE room_id = '{s.Room.Value}'").ConfigureAwait(true);
        ClearedForEveryone cleared = await this.ClearAsync(s, s.Owner, OrganizationRole.Member, upTo: 3).ConfigureAwait(true);

        Assert.NotNull(cleared.Event);
        Assert.Equal(3L, Assert.Single(await retention.ListClearedHistoryRoomsAsync(s.Organization, 10).ConfigureAwait(true)).ErasableUpToSeq);
    }

    /// <summary>Two writers of several member rows take them in the same order, whatever order the rows lie in.</summary>
    [Fact]
    public async Task MemberRows_AreLockedInIdOrder()
    {
        Scene s = await this.SeedAsync().ConfigureAwait(true);
        _ = await this.SendAsync(s, s.Owner).ConfigureAwait(true);
        MemberId[] ordered = [.. new[] { s.Owner, s.Member, s.Other }.OrderBy(static m => m.Value.ToString(), StringComparer.Ordinal)];
        // The lowest id is written last, so that a scan of the table meets it last.
        await _db.ExecAdminAsync($"UPDATE room_member SET mention_count = mention_count WHERE room_id = '{s.Room.Value}' AND member_id = '{ordered[0].Value}'").ConfigureAwait(true);

        // Without index scans the rows come in the order they lie, unless the statement says otherwise.
        NpgsqlConnectionStringBuilder unordered = new(_db.RuntimeConnectionString) { Options = "-c enable_indexscan=off -c enable_indexonlyscan=off" };
        NpgsqlDataSource dataSource = PostgresDataSourceFactory.Create(unordered.ConnectionString);
        NpgsqlConnection other = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        Task<ClearedForEveryone> clear;
        await using (dataSource.ConfigureAwait(true))
        await using (other.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await other.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                await LockMemberAsync(other, tx, s.Room, ordered[0]).ConfigureAwait(true);
                clear = new PostgresRoomModerationStore(dataSource)
                    .ClearHistoryForEveryoneAsync(s.Organization, s.Room, s.Owner, OrganizationRole.Member, 1, _db.Now);
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(true);
                // A clear that already held a later row would deadlock here.
                await LockMemberAsync(other, tx, s.Room, ordered[^1]).WaitAsync(s_bound).ConfigureAwait(true);
                await tx.CommitAsync().ConfigureAwait(true);
            }
        }

        Assert.Equal(OpStatus.Ok, (await clear.WaitAsync(s_bound).ConfigureAwait(true)).Status);
    }

    private static async Task LockMemberAsync(NpgsqlConnection connection, NpgsqlTransaction tx, RoomId room, MemberId member)
    {
        using NpgsqlCommand cmd = new($"SELECT 1 FROM room_member WHERE room_id = '{room.Value}' AND member_id = '{member.Value}' FOR UPDATE", connection, tx);
        _ = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
    }

    // The administration's own add, which raises the floor of a private channel.
    private async Task AddAndRaiseAsync(Scene s)
    {
        MemberId newcomer = await _db.AddMemberAsync(s.Organization, Contracts.Identity.Members.MemberStatus.Active).ConfigureAwait(false);
        AdministeredRoomChange change = await new PostgresRoomAdministrationStore(_db.Runtime)
            .AddMembersAsync(s.Organization, s.Room, s.Owner, [newcomer], _db.Now).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, change.Status);
    }

    [Fact]
    public async Task AuditRow_CarriesIdsOnly()
    {
        Scene s = await this.SeedAsync().ConfigureAwait(true);
        _ = await this.SendAsync(s, s.Owner).ConfigureAwait(true);

        _ = await this.ClearAsync(s, s.Owner, OrganizationRole.Member, upTo: 1).ConfigureAwait(true);

        object?[] row = Assert.Single(await _db.AdminRowsAsync(
            $"SELECT actor_member_id, target_member_id, target_id, detail_json::text FROM audit_log WHERE organization_id = $1 AND action = {(short)AuditAction.RoomHistoryClearedForEveryone}",
            s.Organization.Value).ConfigureAwait(true));
        Assert.Equal((s.Owner.Value, null, s.Room.Value, null), ((Guid)row[0]!, row[1], (Guid)row[2]!, row[3]));
    }

    [Theory]
    [InlineData(OrganizationRole.Admin)]
    [InlineData(OrganizationRole.Owner)]
    public async Task OrganizationAdministratorWhoIsOnlyAMember_MayClear(OrganizationRole role)
    {
        Scene s = await this.SeedAsync().ConfigureAwait(true);
        _ = await this.SendAsync(s, s.Owner).ConfigureAwait(true);

        ClearedForEveryone cleared = await this.ClearAsync(s, s.Member, role, upTo: 1).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, cleared.Status);
        Assert.Equal(1L, await this.FloorAsync(s.Room).ConfigureAwait(true));
    }

    [Theory]
    [InlineData("member", OpStatus.Forbidden)]
    [InlineData("moderator", OpStatus.Forbidden)]
    [InlineData("closed", OpStatus.Forbidden)]
    [InlineData("deleted", OpStatus.NotFound)]
    [InlineData("outsider", OpStatus.NotFound)]
    [InlineData("direct-third", OpStatus.NotFound)]
    [InlineData("direct-administrator", OpStatus.NotFound)]
    [InlineData("above", OpStatus.Invalid)]
    public async Task Refused_ChangesNothing(string why, OpStatus expected)
    {
        Scene s = await this.SeedAsync().ConfigureAwait(true);
        _ = await this.SendAsync(s, s.Owner).ConfigureAwait(true);
        RoomId room = s.Room;
        MemberId actor = why is "member" or "moderator" ? s.Member : s.Owner;
        long upTo = 1;
        switch (why)
        {
            case "moderator":
                await _db.ExecAdminAsync($"UPDATE room_member SET role = {(short)RoomMemberRole.Moderator} WHERE room_id = '{room.Value}' AND member_id = '{actor.Value}'").ConfigureAwait(true);
                break;
            case "closed":
                await _db.ExecAdminAsync($"UPDATE room SET closed_at = now() WHERE id = '{room.Value}'").ConfigureAwait(true);
                break;
            case "deleted":
                await _db.ExecAdminAsync($"UPDATE room SET archived_at = now() WHERE id = '{room.Value}'").ConfigureAwait(true);
                break;
            case "outsider":
                actor = await _db.AddMemberAsync(s.Organization, Contracts.Identity.Members.MemberStatus.Active).ConfigureAwait(true);
                break;
            case "direct-third" or "direct-administrator":
                actor = s.Other;
                room = await _db.OpenDirectAsync(s.Organization, s.Owner, s.Member).ConfigureAwait(true);
                _ = await this.SendAsync(s with { Room = room }, s.Owner).ConfigureAwait(true);
                break;
            case "above":
                upTo = 2;
                break;
            default:
                break;
        }

        OrganizationRole actorRole = why == "direct-administrator" ? OrganizationRole.Owner : OrganizationRole.Member;
        ClearedForEveryone cleared = await this.ClearAsync(s with { Room = room }, actor, actorRole, upTo).ConfigureAwait(true);

        Assert.Equal((expected, null), (cleared.Status, cleared.Event));
        await this.AssertUntouchedAsync(s, room).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false, "plain")]
    [InlineData(true, "plain")]
    [InlineData(false, "peer-takes-no-strangers")]
    [InlineData(false, "peer-disabled")]
    public async Task DirectChat_IsClearedForBoth_ByEitherOfTheTwo(bool byTheSecond, string peer)
    {
        Scene s = await this.SeedAsync().ConfigureAwait(true);
        RoomId room = await _db.OpenDirectAsync(s.Organization, s.Owner, s.Member).ConfigureAwait(true);
        Scene direct = s with { Room = room };
        _ = await this.SendAsync(direct, s.Owner).ConfigureAwait(true);
        _ = await this.SendAsync(direct, s.Member).ConfigureAwait(true);
        (MemberId actor, MemberId other) = byTheSecond ? (s.Member, s.Owner) : (s.Owner, s.Member);
        if (peer == "peer-takes-no-strangers")
        {
            await _db.ExecAdminAsync($"UPDATE member SET allow_stranger_messages = false WHERE id = '{other.Value}'").ConfigureAwait(true);
        }
        else if (peer == "peer-disabled")
        {
            await _db.ExecAdminAsync($"UPDATE member SET status = {(short)Contracts.Identity.Members.MemberStatus.Disabled} WHERE id = '{other.Value}'").ConfigureAwait(true);
        }

        Assert.Equal(1, (await this.SummaryAsync(direct, other).ConfigureAwait(true)).UnreadCountCapped);

        ClearedForEveryone cleared = await this.ClearAsync(direct, actor, OrganizationRole.Member, upTo: 2).ConfigureAwait(true);

        // What the other had not read is gone from their count, and the system line is not counted.
        Assert.Equal(0, (await this.SummaryAsync(direct, other).ConfigureAwait(true)).UnreadCountCapped);
        Assert.Equal((OpStatus.Ok, actor), (cleared.Status, cleared.Event!.SenderId));
        Assert.Equal(2, cleared.Members.Count);
        Assert.Equal(3L, Assert.Single(await this.SeenAsync(direct, s.Owner).ConfigureAwait(true)));
        Assert.Equal(3L, Assert.Single(await this.SeenAsync(direct, s.Member).ConfigureAwait(true)));
        Assert.Equal(1L, await this.AuditRowsAsync(s, AuditAction.RoomHistoryClearedForEveryone).ConfigureAwait(true));
    }

    [Fact]
    public async Task DirectChat_OpenedAgainAfterTheClear_BringsNothingBack()
    {
        Scene s = await this.SeedAsync().ConfigureAwait(true);
        RoomId room = await _db.OpenDirectAsync(s.Organization, s.Owner, s.Member).ConfigureAwait(true);
        Scene direct = s with { Room = room };
        _ = await this.SendAsync(direct, s.Owner).ConfigureAwait(true);
        _ = await this.ClearAsync(direct, s.Owner, OrganizationRole.Member, upTo: 1).ConfigureAwait(true);

        Assert.Equal(room, await _db.OpenDirectAsync(s.Organization, s.Member, s.Owner).ConfigureAwait(true));
        Assert.Equal(room, await _db.OpenDirectAsync(s.Organization, s.Owner, s.Member).ConfigureAwait(true));

        Assert.Equal(1L, await this.FloorAsync(room).ConfigureAwait(true));
        Assert.Equal(2L, Assert.Single(await this.SeenAsync(direct, s.Owner).ConfigureAwait(true)));
        Assert.Equal(2L, Assert.Single(await this.SeenAsync(direct, s.Member).ConfigureAwait(true)));
    }

    [Fact]
    public async Task UnitRoom_IsClearedByAnOrganizationAdministrator()
    {
        Scene s = await this.SeedAsync().ConfigureAwait(true);
        _ = await this.SendAsync(s, s.Owner).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET managed_source = 1 WHERE id = '{s.Room.Value}'").ConfigureAwait(true);

        ClearedForEveryone cleared = await this.ClearAsync(s, s.Member, OrganizationRole.Admin, upTo: 1).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, cleared.Status);
        Assert.NotNull(cleared.Event);
    }

    [Fact]
    public async Task AnotherOrganization_CannotReachTheRoom()
    {
        Scene a = await this.SeedAsync().ConfigureAwait(true);
        Scene b = await this.SeedAsync().ConfigureAwait(true);
        _ = await this.SendAsync(b, b.Owner).ConfigureAwait(true);

        ClearedForEveryone cleared = await _db.Moderation
            .ClearHistoryForEveryoneAsync(a.Organization, b.Room, a.Owner, OrganizationRole.Owner, 1, _db.Now).ConfigureAwait(true);

        Assert.Equal((OpStatus.NotFound, null), (cleared.Status, cleared.Event));
        await this.AssertUntouchedAsync(b, b.Room).ConfigureAwait(true);
        Assert.Equal(0L, await this.AuditRowsAsync(a, AuditAction.RoomHistoryClearedForEveryone).ConfigureAwait(true));
    }

    [Theory]
    [InlineData("demoted", OpStatus.Forbidden)]
    [InlineData("closed", OpStatus.Forbidden)]
    public async Task TheRuleIsJudgedAgainUnderTheRoomLock(string change, OpStatus expected)
    {
        Scene s = await this.SeedAsync().ConfigureAwait(true);
        _ = await this.SendAsync(s, s.Owner).ConfigureAwait(true);
        string write = change == "closed"
            ? $"UPDATE room SET closed_at = now() WHERE id = '{s.Room.Value}'"
            : $"UPDATE room_member SET role = 0 WHERE room_id = '{s.Room.Value}' AND member_id = '{s.Owner.Value}'";

        ClearedForEveryone cleared = await this.BehindRoomLockAsync(
            s, write, () => this.ClearAsync(s, s.Owner, OrganizationRole.Member, upTo: 1)).ConfigureAwait(true);

        Assert.Equal((expected, null), (cleared.Status, cleared.Event));
        await this.AssertUntouchedAsync(s, s.Room).ConfigureAwait(true);
    }

    [Fact]
    public async Task AMessageThatCommitsDuringTheClear_Stays()
    {
        Scene s = await this.SeedAsync().ConfigureAwait(true);
        _ = await this.SendAsync(s, s.Owner).ConfigureAwait(true);

        NpgsqlConnection blocker = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        Task send;
        Task<ClearedForEveryone> clear;
        await using (blocker.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await blocker.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                await LockRoomAsync(blocker, tx, s.Room).ConfigureAwait(true);
                // The send queues first, so it commits before the clear reads the room.
                send = this.SendAsync(s, s.Owner, [s.Member]);
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(true);
                clear = this.ClearAsync(s, s.Owner, OrganizationRole.Member, upTo: 1);
                await this.WaitForLockWaitersAsync(2).ConfigureAwait(true);
                await tx.CommitAsync().ConfigureAwait(true);
            }
        }

        await Task.WhenAll(send, clear).WaitAsync(s_bound).ConfigureAwait(true);

        long[] seen = await this.SeenAsync(s, s.Member).ConfigureAwait(true);
        Assert.Equal([2L, 3L], seen);
        RoomSummaryRecord summary = await this.SummaryAsync(s, s.Member).ConfigureAwait(true);
        Assert.Equal((1, 1), (summary.UnreadCountCapped, summary.MentionCount));
    }

    [Fact]
    public async Task TwoClearsAtOnce_EndAtTheHigherPosition()
    {
        Scene s = await this.SeedAsync().ConfigureAwait(true);
        for (int i = 0; i < 4; i++)
        {
            _ = await this.SendAsync(s, s.Owner).ConfigureAwait(true);
        }

        ClearedForEveryone[] both = await Task.WhenAll(
            this.ClearAsync(s, s.Owner, OrganizationRole.Member, upTo: 4),
            this.ClearAsync(s, s.Member, OrganizationRole.Admin, upTo: 2)).WaitAsync(s_bound).ConfigureAwait(true);

        Assert.All(both, static c => Assert.Equal(OpStatus.Ok, c.Status));
        Assert.Equal(4L, await this.FloorAsync(s.Room).ConfigureAwait(true));
        foreach (MemberId member in new[] { s.Owner, s.Member, s.Other })
        {
            Assert.Equal(4L, await this.ClearedAsync(s, member).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task AClearAgainstSendsRecallsAndSingleClears_DoesNotDeadlock()
    {
        Scene s = await this.SeedAsync().ConfigureAwait(true);
        PostgresMessageMutationStore mutations = new(_db.Runtime);
        PostgresRoomPreferenceStore preferences = new(_db.Runtime);
        List<MessageId> sent = [];
        for (int i = 0; i < 20; i++)
        {
            sent.Add(await this.SendAsync(s, s.Owner, [s.Member, s.Other]).ConfigureAwait(true));
        }

        for (int round = 0; round < 10; round++)
        {
            long upTo = await this.LastSeqAsync(s.Room).ConfigureAwait(true);
            await Task.WhenAll(
                this.ClearAsync(s, s.Owner, OrganizationRole.Member, upTo),
                this.SendAsync(s, s.Owner, [s.Member, s.Other]),
                mutations.RecallMessageAsync(s.Organization, s.Room, sent[round], s.Owner, true, false, TimeSpan.FromDays(1), _db.Now),
                preferences.ClearRoomHistoryAsync(s.Organization, s.Room, s.Member, upTo),
                this.SendAsync(s, s.Other, [s.Member]),
                mutations.RecallMessageAsync(s.Organization, s.Room, sent[19 - round], s.Owner, true, false, TimeSpan.FromDays(1), _db.Now))
                .WaitAsync(s_bound).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ClearedFile_IsGoneForTheMember_UntilAMessageAboveHoldsIt()
    {
        Scene s = await this.SeedAsync().ConfigureAwait(true);
        StorageObjectId file = StorageObjectId.NewVersion7();
        _ = await this.SendAsync(s, s.Owner).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE message SET attachment_object_id = '{file.Value}' WHERE room_id = '{s.Room.Value}' AND seq = 1").ConfigureAwait(true);
        Assert.False(await _db.RoomAccess.IsFileClearedForMemberAsync(s.Organization, s.Room, s.Member, file).ConfigureAwait(true));

        _ = await this.ClearAsync(s, s.Owner, OrganizationRole.Member, upTo: 1).ConfigureAwait(true);

        Assert.True(await _db.RoomAccess.IsFileClearedForMemberAsync(s.Organization, s.Room, s.Member, file).ConfigureAwait(true));
        Assert.False(await _db.RoomAccess.IsFileClearedForMemberAsync(s.Organization, s.Room, s.Member, StorageObjectId.NewVersion7()).ConfigureAwait(true));

        // The read behind a download link answers the same beside the membership; a file no message holds is not cleared.
        Assert.True(await this.ForFileAsync(s, file).ConfigureAwait(true));
        Assert.False(await this.ForFileAsync(s, StorageObjectId.NewVersion7()).ConfigureAwait(true));

        _ = await this.SendAsync(s, s.Owner).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE message SET attachment_object_id = '{file.Value}' WHERE room_id = '{s.Room.Value}' AND seq = 3").ConfigureAwait(true);

        Assert.False(await _db.RoomAccess.IsFileClearedForMemberAsync(s.Organization, s.Room, s.Member, file).ConfigureAwait(true));
        Assert.False(await this.ForFileAsync(s, file).ConfigureAwait(true));

        _ = await _db.Moderation.DeleteRoomAsync(s.Organization, s.Room, s.Owner, _db.Now).ConfigureAwait(true);
        Assert.Null((await _db.Rooms.GetLiveRoomMemberForFileAsync(s.Organization, s.Room, s.Member, file).ConfigureAwait(true)).Member);
    }

    [Fact]
    public async Task Dissolving_WritesItsAuditRow_AndARefusedOneWritesNone()
    {
        Scene s = await this.SeedAsync().ConfigureAwait(true);

        Assert.NotEmpty(await _db.Moderation.DeleteRoomAsync(s.Organization, s.Room, s.Owner, _db.Now).ConfigureAwait(true));
        Assert.Empty(await _db.Moderation.DeleteRoomAsync(s.Organization, s.Room, s.Owner, _db.Now).ConfigureAwait(true));

        object?[] row = Assert.Single(await _db.AdminRowsAsync(
            $"SELECT actor_member_id, target_id, detail_json::text FROM audit_log WHERE organization_id = $1 AND action = {(short)AuditAction.RoomDeleted}",
            s.Organization.Value).ConfigureAwait(true));
        Assert.Equal((s.Owner.Value, s.Room.Value, null), ((Guid)row[0]!, (Guid)row[1]!, row[2]));
    }

    private static async Task LockRoomAsync(NpgsqlConnection connection, NpgsqlTransaction tx, RoomId room)
    {
        using NpgsqlCommand cmd = new($"SELECT 1 FROM room WHERE id = '{room.Value}' FOR UPDATE", connection, tx);
        _ = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
    }

    private async Task<T> BehindRoomLockAsync<T>(Scene s, string write, Func<Task<T>> blocked)
    {
        NpgsqlConnection connection = await _db.Admin.OpenConnectionAsync().ConfigureAwait(false);
        Task<T> pending;
        await using (connection.ConfigureAwait(false))
        {
            NpgsqlTransaction tx = await connection.BeginTransactionAsync().ConfigureAwait(false);
            await using (tx.ConfigureAwait(false))
            {
                await LockRoomAsync(connection, tx, s.Room).ConfigureAwait(false);
                pending = blocked();
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(false);
                using NpgsqlCommand cmd = new(write, connection, tx);
                _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
                await tx.CommitAsync().ConfigureAwait(false);
            }
        }

        return await pending.WaitAsync(s_bound).ConfigureAwait(false);
    }

    private async Task WaitForLockWaitersAsync(int count)
    {
        using CancellationTokenSource cts = new(s_bound);
        while (await _db.AdminScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND usename = 'nx_runtime'").ConfigureAwait(false) < count)
        {
            cts.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }
    }

    private async Task<Scene> SeedAsync()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("cfe", 3).ConfigureAwait(false);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(false);
        return new Scene(organization, room, members[0], members[1], members[2]);
    }

    private async Task<MessageId> SendAsync(Scene s, MemberId sender, IReadOnlyList<MemberId>? mentions = null)
    {
        ChatStoreAppendResult sent = await _db.Timeline
            .AppendMessageAsync(s.Organization, _db.Request(s.Room, sender, mentions: mentions)).ConfigureAwait(false);
        Assert.Equal(ChatStoreAppendStatus.Appended, sent.Status);
        return sent.Message!.Id;
    }

    private async Task<bool> ForFileAsync(Scene s, StorageObjectId file)
    {
        (RoomMemberRecord? member, bool cleared) = await _db.Rooms.GetLiveRoomMemberForFileAsync(s.Organization, s.Room, s.Member, file).ConfigureAwait(false);
        Assert.Equal(s.Member, member!.MemberId);
        return cleared;
    }

    private Task<ClearedForEveryone> ClearAsync(Scene s, MemberId actor, OrganizationRole role, long upTo)
        => _db.Moderation.ClearHistoryForEveryoneAsync(s.Organization, s.Room, actor, role, upTo, _db.Now);

    private async Task AssertUntouchedAsync(Scene s, RoomId room)
    {
        Assert.Equal(0L, await this.FloorAsync(room).ConfigureAwait(false));
        Assert.Equal(1L, await this.LastSeqAsync(room).ConfigureAwait(false));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM room_member WHERE room_id = $1 AND cleared_before_seq <> 0", room.Value).ConfigureAwait(false));
        Assert.Equal(0L, await this.AuditRowsAsync(s, AuditAction.RoomHistoryClearedForEveryone).ConfigureAwait(false));
    }

    private async Task<long[]> SeenAsync(Scene s, MemberId member)
    {
        (_, IReadOnlyList<MessageRecord> messages) = await _db.Timeline.SyncRoomDeltaAsync(s.Organization, s.Room, member, 0, 100).ConfigureAwait(false);
        return [.. messages.Select(static m => m.RoomSeq)];
    }

    private async Task<RoomSummaryRecord> SummaryAsync(Scene s, MemberId member)
        => Assert.Single(await _db.Timeline.SyncRoomsAsync(s.Organization, member).ConfigureAwait(false), r => r.RoomId == s.Room);

    private Task<long> ClearedAsync(Scene s, MemberId member)
        => _db.AdminScalarAsync<long>("SELECT cleared_before_seq FROM room_member WHERE room_id = $1 AND member_id = $2", s.Room.Value, member.Value);

    private Task<long> FloorAsync(RoomId room)
        => _db.AdminScalarAsync<long>("SELECT history_floor_seq FROM room WHERE id = $1", room.Value);

    private Task<long> LastSeqAsync(RoomId room)
        => _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value);

    private Task<long> AuditRowsAsync(Scene s, AuditAction action)
        => _db.AdminScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE organization_id = $1 AND action = {(short)action}", s.Organization.Value);

    private sealed record Scene(OrganizationId Organization, RoomId Room, MemberId Owner, MemberId Member, MemberId Other);
}
