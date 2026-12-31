// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Xunit;

namespace Nx.Application.Tests.Chat;

/// <summary>Testcontainers evidence for the audited oversee store: real RLS, same-transaction audit row, keyset paging and zero side effects.</summary>
[Trait("Category", "Integration")]
public sealed class ChatOverseeStoreIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;
    private PostgresRoomOverseeStore _store = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync(withDevices: true).ConfigureAwait(false);
        _store = new PostgresRoomOverseeStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task ReadOverseeHistory_RealRls_CrossOrganization_ReturnsNotFoundAndNoRows()
    {
        (OrganizationId organizationA, List<MemberId> membersA) = await _db.SeedOrganizationAsync("ovsa", 3).ConfigureAwait(true);
        (OrganizationId organizationB, List<MemberId> membersB) = await _db.SeedOrganizationAsync("ovsb", 2).ConfigureAwait(true);
        RoomId roomA = await _db.CreateChannelAsync(organizationA, RoomKind.PrivateChannel, membersA[1], [membersA[1], membersA[2]]).ConfigureAwait(true);
        _ = await _db.Timeline.AppendMessageAsync(organizationA, _db.Request(roomA, membersA[1], "organization a secret")).ConfigureAwait(true);

        OverseeReadOutcome outcome = await _store
            .ReadOverseeHistoryAsync(organizationB, membersB[0], roomA, long.MaxValue, 50, _db.Now)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, outcome.Status);
        Assert.Empty(outcome.Messages);
        Assert.Equal(0, await this.AuditCountAsync(organizationA).ConfigureAwait(true));
        Assert.Equal(0, await this.AuditCountAsync(organizationB).ConfigureAwait(true));
    }

    [Fact]
    public async Task ReadOverseeHistory_MessageHiddenByAMember_IsStillReturned()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("ovsh", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[1], [members[1], members[2]]).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[1], "kept for audit")).ConfigureAwait(true);
        Assert.Equal(HistoryHideOutcome.Changed, await new PostgresRoomPreferenceStore(_db.Runtime)
            .HideMessageForMemberAsync(organization, room, members[2], sent.Message!.Id, _db.Now).ConfigureAwait(true));

        OverseeReadOutcome outcome = await _store
            .ReadOverseeHistoryAsync(organization, members[0], room, long.MaxValue, 50, _db.Now)
            .ConfigureAwait(true);

        Assert.Equal(sent.Message.Id, Assert.Single(outcome.Messages).Id);
    }

    [Fact]
    public async Task ReadOverseeHistory_InsertsOneAuditLogRowInSameTransaction()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("ovsr", 3).ConfigureAwait(true);
        MemberId auditor = members[0];
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[1], [members[1], members[2]]).ConfigureAwait(true);
        for (int i = 1; i <= 3; i++)
        {
            _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[1], $"body-{i}")).ConfigureAwait(true);
        }

        await _db.ExecAdminAsync(
            $"UPDATE message SET recalled_at = now() WHERE organization_id = '{organization.Value}' AND room_id = '{room.Value}' AND seq = 2").ConfigureAwait(true);
        await _db.ExecAdminAsync(
            $"UPDATE message SET expires_at = '{_db.Now.AddMinutes(-5):O}' WHERE organization_id = '{organization.Value}' AND room_id = '{room.Value}' AND seq = 3").ConfigureAwait(true);

        OverseeReadOutcome outcome = await _store
            .ReadOverseeHistoryAsync(organization, auditor, room, long.MaxValue, 50, _db.Now)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.False(outcome.HasMore);
        Assert.Equal([1L, 2L], [.. outcome.Messages.Select(static m => m.RoomSeq)]);
        Assert.Equal("body-1", outcome.Messages[0].Body);
        Assert.Null(outcome.Messages[1].Body);

        List<object?[]> rows = await _db.AdminRowsAsync(
            "SELECT action, actor_member_id, target_kind, target_id, detail_json::text FROM audit_log WHERE organization_id = $1 AND action = $2",
            organization.Value,
            (short)AuditAction.ChatOverseeRoomRead).ConfigureAwait(true);
        object?[] row = Assert.Single(rows);
        Assert.Equal((short)AuditAction.ChatOverseeRoomRead, Convert.ToInt16(row[0], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(auditor.Value, (Guid)row[1]!);
        Assert.Equal((short)AuditTargetKind.Room, Convert.ToInt16(row[2], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(room.Value, (Guid)row[3]!);
        string detail = (string)row[4]!;
        Assert.Contains("\"count\": 2", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("body-", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("send-path", detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadOverseeHistory_AuditInsertFails_ReturnsNoDataAndLeavesNoAuditRow()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("ovsf", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[1], [members[1], members[2]]).ConfigureAwait(true);
        _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[1], "must not leak")).ConfigureAwait(true);
        await _db.ExecAdminAsync(
            $"""
            CREATE FUNCTION nx_test_fail_oversee_audit() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.action = {(short)AuditAction.ChatOverseeRoomRead} THEN
                    RAISE EXCEPTION 'forced audit failure';
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER nx_test_fail_oversee_audit BEFORE INSERT ON audit_log
                FOR EACH ROW EXECUTE FUNCTION nx_test_fail_oversee_audit();
            """).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<PostgresException>(
            () => _store.ReadOverseeHistoryAsync(organization, members[0], room, long.MaxValue, 50, _db.Now)).ConfigureAwait(true);

        await _db.ExecAdminAsync("DROP TRIGGER nx_test_fail_oversee_audit ON audit_log; DROP FUNCTION nx_test_fail_oversee_audit();").ConfigureAwait(true);
        Assert.Equal(0, await this.AuditCountAsync(organization, AuditAction.ChatOverseeRoomRead).ConfigureAwait(true));
    }

    [Fact]
    public async Task ReadOverseeHistory_DirectAndMemberRooms_AreNotFoundAndConflictWithoutAudit()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("ovsd", 3).ConfigureAwait(true);
        RoomId direct = await _db.OpenDirectAsync(organization, members[1], members[2]).ConfigureAwait(true);
        RoomId memberRoom = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[1], [members[0], members[1]]).ConfigureAwait(true);

        OverseeReadOutcome dm = await _store.ReadOverseeHistoryAsync(organization, members[0], direct, long.MaxValue, 50, _db.Now).ConfigureAwait(true);
        OverseeReadOutcome mine = await _store.ReadOverseeHistoryAsync(organization, members[0], memberRoom, long.MaxValue, 50, _db.Now).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, dm.Status);
        Assert.Equal(OpStatus.Conflict, mine.Status);
        Assert.Equal(0, await this.AuditCountAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task ListOverseeRooms_ExcludesMemberRoomsAndDirects_Keyset()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("ovsk", 3).ConfigureAwait(true);
        MemberId auditor = members[0];
        List<RoomId> expected = [];
        for (int i = 0; i < 5; i++)
        {
            expected.Add(await _db.CreateChannelAsync(
                organization,
                i % 2 == 0 ? RoomKind.PublicChannel : RoomKind.PrivateChannel,
                members[1],
                [members[1], members[2]]).ConfigureAwait(true));
        }

        _ = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[1], [auditor, members[1]]).ConfigureAwait(true);
        _ = await _db.OpenDirectAsync(organization, members[1], members[2]).ConfigureAwait(true);
        (OrganizationId otherOrganization, List<MemberId> otherMembers) = await _db.SeedOrganizationAsync("ovso", 2).ConfigureAwait(true);
        _ = await _db.CreateChannelAsync(otherOrganization, RoomKind.PublicChannel, otherMembers[0], [otherMembers[0]]).ConfigureAwait(true);

        List<RoomId> collected = [];
        RoomId cursor = RoomId.Empty;
        List<bool> hasMoreFlags = [];
        for (int page = 0; page < 5; page++)
        {
            (bool hasMore, IReadOnlyList<OverseeRoomRecord> rooms) = await _store
                .ListOverseeRoomsAsync(organization, auditor, cursor, 2, _db.Now).ConfigureAwait(true);
            hasMoreFlags.Add(hasMore);
            collected.AddRange(rooms.Select(static r => r.RoomId));
            if (!hasMore)
            {
                break;
            }

            cursor = rooms[^1].RoomId;
        }

        Assert.Equal([true, true, false], hasMoreFlags);
        Assert.Equal([.. expected.Select(static r => r.Value).Order()], [.. collected.Select(static r => r.Value)]);
        Assert.Equal(3, await this.AuditCountAsync(organization, AuditAction.ChatOverseeRoomsListed).ConfigureAwait(true));
    }

    [Fact]
    public async Task ListOverseeRooms_MapsEachColumnToItsField()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("ovsc", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[1], [members[1], members[2]]).ConfigureAwait(true);
        // No two columns hold the same value, so a shifted ordinal cannot pass.
        await _db.ExecAdminAsync(
            $"UPDATE room SET name = 'listed name', topic = 'listed topic', last_seq = 41, member_count = 17 WHERE organization_id = '{organization.Value}' AND id = '{room.Value}'").ConfigureAwait(true);

        (_, IReadOnlyList<OverseeRoomRecord> rooms) = await _store
            .ListOverseeRoomsAsync(organization, members[0], RoomId.Empty, 10, _db.Now).ConfigureAwait(true);

        OverseeRoomRecord listed = Assert.Single(rooms);
        Assert.Equal(
            (room, RoomKind.PrivateChannel, "listed name", "listed topic", 41L, 17),
            (listed.RoomId, listed.Kind, listed.Name, listed.Topic, listed.LastSeq, listed.MemberCount));
    }

    [Fact]
    public async Task ListOverseeRooms_MarksADeletedChannel_NotALiveOrAClosedOne()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("ovsd", 3).ConfigureAwait(true);
        RoomId live = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[1], [members[1], members[2]]).ConfigureAwait(true);
        RoomId deleted = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[1], [members[1], members[2]]).ConfigureAwait(true);
        RoomId closed = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[1], [members[1], members[2]]).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET archived_at = now() WHERE organization_id = '{organization.Value}' AND id = '{deleted.Value}'").ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET closed_at = now() WHERE organization_id = '{organization.Value}' AND id = '{closed.Value}'").ConfigureAwait(true);

        (_, IReadOnlyList<OverseeRoomRecord> rooms) = await _store
            .ListOverseeRoomsAsync(organization, members[0], RoomId.Empty, 10, _db.Now).ConfigureAwait(true);

        Assert.Equal(
            new Dictionary<RoomId, bool> { [live] = false, [deleted] = true, [closed] = false },
            rooms.ToDictionary(static r => r.RoomId, static r => r.IsDeleted));
    }

    [Fact]
    public async Task OverseeRead_LeavesRoomMemberAndMessageTablesUnchanged()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("ovsu", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[1], [members[1], members[2]]).ConfigureAwait(true);
        for (int i = 1; i <= 3; i++)
        {
            _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[1], $"m{i}", mentions: [members[2]])).ConfigureAwait(true);
        }

        string before = await this.StateFingerprintAsync(organization).ConfigureAwait(true);

        _ = await _store.ListOverseeRoomsAsync(organization, members[0], RoomId.Empty, 50, _db.Now).ConfigureAwait(true);
        _ = await _store.ReadOverseeHistoryAsync(organization, members[0], room, long.MaxValue, 50, _db.Now).ConfigureAwait(true);

        Assert.Equal(before, await this.StateFingerprintAsync(organization).ConfigureAwait(true));
        Assert.Equal(0, await _db.AdminScalarAsync<int>("SELECT count(*)::int FROM room_member WHERE organization_id = $1 AND member_id = $2", organization.Value, members[0].Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task ReadOverseeHistory_ReturnsReactionChips_ViewerNeutral()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("ovsx", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[1], [members[1], members[2]]).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[1], "co phan ung")).ConfigureAwait(true);
        await this.InsertReactionAsync(organization, room, sent.Message!.Id, members[1], 2).ConfigureAwait(true);
        await this.InsertReactionAsync(organization, room, sent.Message.Id, members[2], 1).ConfigureAwait(true);

        OverseeReadOutcome outcome = await _store.ReadOverseeHistoryAsync(organization, members[0], room, long.MaxValue, 50, _db.Now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        MessageReactionSummary chip = Assert.Single(Assert.Single(outcome.Messages).Reactions);
        Assert.Equal(2, chip.Count);
        Assert.False(chip.ReactedByMe);
        Assert.Equal([members[1], members[2]], [.. chip.ReactorIds]);
        Assert.Equal(1, await this.AuditCountAsync(organization, AuditAction.ChatOverseeRoomRead).ConfigureAwait(true));
    }

    [Fact]
    public async Task ReadOverseeHistory_WithReactions_LeavesRoomAndReactionsUntouched()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("ovsy", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[1], [members[1], members[2]]).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[1], "doc thoi")).ConfigureAwait(true);
        await this.InsertReactionAsync(organization, room, sent.Message!.Id, members[2], 1).ConfigureAwait(true);

        const string Snapshot = "SELECT (SELECT count(*) FROM message_reaction WHERE organization_id = $1)::text || '/' || (SELECT last_seq FROM room WHERE id = $2)::text || '/' || coalesce((SELECT string_agg(mod_seq::text, ',' ORDER BY seq) FROM message WHERE organization_id = $1), '')";
        List<object?[]> before = await _db.AdminRowsAsync(Snapshot, organization.Value, room.Value).ConfigureAwait(true);

        OverseeReadOutcome outcome = await _store.ReadOverseeHistoryAsync(organization, members[0], room, long.MaxValue, 50, _db.Now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        List<object?[]> after = await _db.AdminRowsAsync(Snapshot, organization.Value, room.Value).ConfigureAwait(true);
        Assert.Equal(before.Single()[0], after.Single()[0]);
        Assert.Equal(1, await this.AuditCountAsync(organization, AuditAction.ChatOverseeRoomRead).ConfigureAwait(true));
    }

    private Task InsertReactionAsync(OrganizationId organization, RoomId room, MessageId message, MemberId member, int secondsAgo)
        => _db.ExecAdminAsync(
            $"INSERT INTO message_reaction (organization_id, room_id, message_id, member_id, emoji, created_at) VALUES ('{organization.Value}', '{room.Value}', '{message.Value}', '{member.Value}', '{"\U0001F44D"}', now() - interval '{secondsAgo} seconds')");

    private async Task<string> StateFingerprintAsync(OrganizationId organization)
    {
        List<object?[]> members = await _db.AdminRowsAsync(
            "SELECT room_id, member_id, last_read_seq, mention_count FROM room_member WHERE organization_id = $1 ORDER BY room_id, member_id",
            organization.Value).ConfigureAwait(true);
        List<object?[]> messages = await _db.AdminRowsAsync(
            "SELECT id, seq, mod_seq, recalled_at, edited_at FROM message WHERE organization_id = $1 ORDER BY seq, id",
            organization.Value).ConfigureAwait(true);
        int outbox = await _db.AdminScalarAsync<int>("SELECT count(*)::int FROM notification_outbox WHERE organization_id = $1", organization.Value).ConfigureAwait(true);
        return string.Join('|', members.Select(static r => string.Join(',', r)))
            + "#" + string.Join('|', messages.Select(static r => string.Join(',', r)))
            + "#" + outbox;
    }

    private Task<int> AuditCountAsync(OrganizationId organization, AuditAction? action = null)
        => action is { } a
            ? _db.AdminScalarAsync<int>("SELECT count(*)::int FROM audit_log WHERE organization_id = $1 AND action = $2", organization.Value, (short)a)
            : _db.AdminScalarAsync<int>("SELECT count(*)::int FROM audit_log WHERE organization_id = $1 AND action IN ($2, $3)", organization.Value, (short)AuditAction.ChatOverseeRoomRead, (short)AuditAction.ChatOverseeRoomsListed);
}
