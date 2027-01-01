// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Common;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Xunit;

namespace Nx.Application.Tests.Chat.Rooms;

/// <summary>Channel administration on PostgreSQL under the runtime role: what it shows, what it changes, and what it records.</summary>
[Trait("Category", "Integration")]
public sealed class RoomAdministrationStoreIntegrationTests : IAsyncLifetime
{
    private const string Secret = "cau tra loi bi mat";

    private SendPathHarness _db = null!;
    private PostgresRoomAdministrationStore _store = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _store = new PostgresRoomAdministrationStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task PersonAddedToAPrivateChannel_GetsNoEarlierMessageByAnyRead()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("adm", 4).ConfigureAwait(true);
        (MemberId admin, MemberId owner, MemberId added) = (members[0], members[1], members[3]);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, owner, [owner, members[2]]).ConfigureAwait(true);
        ChatStoreAppendResult old = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, owner, Secret)).ConfigureAwait(true);
        // The room lets new members read its history; an addition by an administrator must not.
        Assert.True((await _db.Rooms.GetRoomAsync(organization, room).ConfigureAwait(true))!.AllowNewMemberHistory);

        AdministeredRoomChange change = await _store.AddMembersAsync(organization, room, admin, [added], _db.Now).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, change.Status);
        _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, owner, "after", replyTo: old.Message!.Id)).ConfigureAwait(true);

        (_, IReadOnlyList<MessageRecord> history) = await _db.Timeline
            .GetRoomHistoryBeforeAsync(organization, room, added, long.MaxValue, 50).ConfigureAwait(true);
        RoomDelta delta = await _db.Timeline.SyncRoomDeltaAsync(organization, room, added, 0, 50).ConfigureAwait(true);
        IReadOnlyList<RoomSummaryRecord> rooms = await _db.Timeline.SyncRoomsAsync(organization, added).ConfigureAwait(true);
        PostgresMessageSearchStore search = new(_db.Runtime);
        IReadOnlyList<MessageRecord> inRoom = await search.SearchRoomMessagesAsync(organization, room, added, "bi mat", null, null, null, 20).ConfigureAwait(true);
        IReadOnlyList<MessageRecord> everywhere = await search.SearchMessagesAllRoomsAsync(organization, added, "bi mat", null, null, null, 20).ConfigureAwait(true);

        Assert.DoesNotContain(history, m => m.Id == old.Message.Id);
        Assert.DoesNotContain(delta.Messages, m => m.Id == old.Message.Id);
        Assert.Empty(inRoom);
        Assert.Empty(everywhere);
        // The reply arrives, and it carries the id of what it answers, never its text.
        Assert.DoesNotContain(history, m => m.Body is { } body && body.Contains(Secret, StringComparison.Ordinal));
        Assert.Contains(history, static m => m.Body == "after");
        RoomSummaryRecord summary = Assert.Single(rooms);
        Assert.Equal("after", summary.LastMessagePreview);
        // Somebody who was there still finds it: the reads above are not simply empty.
        Assert.NotEmpty(await search.SearchRoomMessagesAsync(organization, room, owner, "bi mat", null, null, null, 20).ConfigureAwait(true));
    }

    [Fact]
    public async Task ClosedChannel_TakesNoMessageAndNoEdit_AndIsStillReadable()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("admc", 3).ConfigureAwait(true);
        (MemberId admin, MemberId owner) = (members[0], members[1]);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, owner, [owner, members[2]]).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, owner, "before closing")).ConfigureAwait(true);

        AdministeredRoomChange closed = await _store.SetClosedAsync(organization, room, admin, true, _db.Now).ConfigureAwait(true);

        Assert.Equal(RoomSystemEventCodes.AdministratorClosedRoom, closed.Event!.Body);
        ChatStoreAppendResult refused = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, owner, "too late")).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.RoomArchived, refused.Status);
        MessageMutationResult edit = await new PostgresMessageMutationStore(_db.Runtime)
            .EditMessageAsync(organization, room, sent.Message!.Id, owner, "changed", _db.Now).ConfigureAwait(true);
        Assert.NotEqual(MessageMutationStatus.Updated, edit.Status);
        RoomSummaryRecord summary = Assert.Single(await _db.Timeline.SyncRoomsAsync(organization, members[2]).ConfigureAwait(true));
        Assert.True(summary.IsClosed);
        // A room event is not a preview.
        Assert.Equal("before closing", summary.LastMessagePreview);

        _ = await _store.SetClosedAsync(organization, room, admin, false, _db.Now).ConfigureAwait(true);
        ChatStoreAppendResult accepted = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, owner, "again")).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, accepted.Status);
    }

    [Fact]
    public async Task EveryChange_IsAuditedWithIdsOnly()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("adma", 4).ConfigureAwait(true);
        (MemberId admin, MemberId owner, MemberId other) = (members[0], members[1], members[2]);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, owner, [owner, other]).ConfigureAwait(true);
        _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, owner, Secret)).ConfigureAwait(true);

        _ = await _store.ListMembersAsync(organization, room, admin, string.Empty, MemberId.Empty, default, 50, _db.Now).ConfigureAwait(true);
        _ = await _store.SetRoleAsync(organization, room, admin, other, RoomMemberRole.Owner, _db.Now).ConfigureAwait(true);
        _ = await _store.AddMembersAsync(organization, room, admin, [members[3]], _db.Now).ConfigureAwait(true);
        _ = await _store.RemoveMemberAsync(organization, room, admin, members[3], _db.Now).ConfigureAwait(true);
        _ = await _store.SetClosedAsync(organization, room, admin, true, _db.Now).ConfigureAwait(true);

        List<object?[]> rows = await _db.AdminRowsAsync(
            "SELECT action, actor_member_id, target_kind, target_id, coalesce(detail_json::text, '') FROM audit_log "
            + "WHERE organization_id = $1 AND action BETWEEN 63 AND 67 ORDER BY action",
            organization.Value).ConfigureAwait(true);

        Assert.Equal(
            [AuditAction.RoomRoleChangedByAdministrator, AuditAction.RoomMemberAddedByAdministrator, AuditAction.RoomMemberRemovedByAdministrator, AuditAction.RoomClosedStateChanged, AuditAction.PrivateRoomMembersViewed],
            rows.Select(static r => (AuditAction)Convert.ToInt16(r[0], CultureInfo.InvariantCulture)));
        Assert.All(rows, r =>
        {
            Assert.Equal(admin.Value, (Guid)r[1]!);
            Assert.Equal((short)AuditTargetKind.Room, Convert.ToInt16(r[2], CultureInfo.InvariantCulture));
            Assert.Equal(room.Value, (Guid)r[3]!);
            Assert.Contains((string)r[4]!, (string[])["", "{}", "{\"owner\": 1}", "{\"closed\": 1}"]);
        });
        // The system messages carry a code: no name, no text of anybody.
        List<object?[]> events = await _db.AdminRowsAsync(
            "SELECT body FROM message WHERE organization_id = $1 AND kind = $2",
            organization.Value,
            (short)MessageKind.System).ConfigureAwait(true);
        Assert.Equal(4, events.Count);
        Assert.All(events, static e => Assert.StartsWith("admin.", (string)e[0]!, StringComparison.Ordinal));
    }

    [Fact]
    public async Task List_HoldsChannelsOfOneOrganizationOnly_AndFiltersThem()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("adml", 3).ConfigureAwait(true);
        (OrganizationId other, List<MemberId> otherMembers) = await _db.SeedOrganizationAsync("admo", 2).ConfigureAwait(true);
        (MemberId admin, MemberId owner) = (members[0], members[1]);
        RoomId classRoom = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, owner, [owner, members[2]]).ConfigureAwait(true);
        RoomId staffRoom = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, owner, [owner]).ConfigureAwait(true);
        RoomId ownerless = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, owner, [members[2]]).ConfigureAwait(true);
        _ = await _db.OpenDirectAsync(organization, owner, members[2]).ConfigureAwait(true);
        RoomId foreign = await _db.CreateChannelAsync(other, RoomKind.PublicChannel, otherMembers[0], [otherMembers[0]]).ConfigureAwait(true);
        await this.RenameAsync(classRoom, "Lớp 10A").ConfigureAwait(true);
        await this.RenameAsync(staffRoom, "Giáo viên").ConfigureAwait(true);
        await this.RenameAsync(ownerless, "Trực nhật 50%").ConfigureAwait(true);
        await _db.ExecAdminAsync(
            $"UPDATE room SET created_at = '{_db.Now.AddDays(-200):O}' WHERE id = '{staffRoom.Value}'").ConfigureAwait(true);
        _ = await _store.SetClosedAsync(organization, classRoom, admin, true, _db.Now).ConfigureAwait(true);

        Assert.Equal([staffRoom, classRoom, ownerless], await this.IdsAsync(organization).ConfigureAwait(true));
        Assert.Equal([classRoom], await this.IdsAsync(organization, "lop 10a").ConfigureAwait(true));
        Assert.Equal([staffRoom], await this.IdsAsync(organization, "GIAO VIEN").ConfigureAwait(true));
        // A wildcard of LIKE is an ordinary character in a name.
        Assert.Equal([ownerless], await this.IdsAsync(organization, "50%").ConfigureAwait(true));
        Assert.Empty(await this.IdsAsync(organization, "_").ConfigureAwait(true));
        Assert.Equal([classRoom], await this.IdsAsync(organization, kind: AdministeredRoomKindFilter.Private).ConfigureAwait(true));
        Assert.Equal([ownerless], await this.IdsAsync(organization, filter: AdministeredRoomFilter.WithoutOwner).ConfigureAwait(true));
        Assert.Equal([staffRoom], await this.IdsAsync(organization, filter: AdministeredRoomFilter.Inactive).ConfigureAwait(true));
        Assert.Equal([classRoom], await this.IdsAsync(organization, filter: AdministeredRoomFilter.Closed).ConfigureAwait(true));
        Assert.Equal([classRoom, ownerless], await this.IdsAsync(organization, after: staffRoom).ConfigureAwait(true));
        Assert.Equal([foreign], await this.IdsAsync(other).ConfigureAwait(true));

        AdministeredRoomRecord first = (await this.ListAsync(organization).ConfigureAwait(true)).First(r => r.RoomId == classRoom);
        Assert.Equal(1, first.OwnerCount);
        _ = Assert.Single(first.OwnerNames);
        Assert.True(first.IsClosed);
    }

    [Fact]
    public async Task AnotherOrganization_CanNeitherReadNorChangeARoom()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("admx", 3).ConfigureAwait(true);
        (OrganizationId other, List<MemberId> otherMembers) = await _db.SeedOrganizationAsync("admy", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], [members[0], members[1]]).ConfigureAwait(true);
        MemberId stranger = otherMembers[0];

        Assert.Equal(OpStatus.NotFound, (await _store.ListMembersAsync(other, room, stranger, string.Empty, MemberId.Empty, default, 50, _db.Now).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await _store.SetRoleAsync(other, room, stranger, members[1], RoomMemberRole.Owner, _db.Now).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await _store.AddMembersAsync(other, room, stranger, [otherMembers[1]], _db.Now).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await _store.RemoveMemberAsync(other, room, stranger, members[1], _db.Now).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await _store.SetClosedAsync(other, room, stranger, true, _db.Now).ConfigureAwait(true)).Status);

        Assert.Equal(2, (await _db.Rooms.GetRoomAsync(organization, room).ConfigureAwait(true))!.MemberCount);
    }

    [Fact]
    public async Task HistoryFloor_HoldsAgainstAnOwnerTheAdministratorAppointed_AndEveryLaterWayIn()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("admf", 6).ConfigureAwait(true);
        (MemberId admin, MemberId owner, MemberId stayer) = (members[0], members[1], members[2]);
        (MemberId accomplice, MemberId later, MemberId last) = (members[3], members[4], members[5]);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, owner, [owner, stayer]).ConfigureAwait(true);
        _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, owner, Secret)).ConfigureAwait(true);

        // The administrator lets an accomplice in, makes them owner, and the accomplice brings the administrator in.
        _ = await _store.AddMembersAsync(organization, room, admin, [accomplice], _db.Now).ConfigureAwait(true);
        _ = await _store.SetRoleAsync(organization, room, admin, accomplice, RoomMemberRole.Owner, _db.Now).ConfigureAwait(true);
        _ = await _db.Rooms.AddRoomMembersAsync(organization, room, [admin], _db.Now).ConfigureAwait(true);
        await this.AssertNeverReadsTheSecretAsync(organization, room, admin).ConfigureAwait(true);

        // Switching the room's setting for new members off and on again lowers nothing.
        await _db.ExecAdminAsync($"UPDATE room SET allow_new_member_history = false WHERE id = '{room.Value}'").ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET allow_new_member_history = true WHERE id = '{room.Value}'").ConfigureAwait(true);
        _ = await _db.Rooms.AddRoomMembersAsync(organization, room, [later], _db.Now).ConfigureAwait(true);
        await this.AssertNeverReadsTheSecretAsync(organization, room, later).ConfigureAwait(true);

        // Somebody who was there keeps reading; once they leave and come back they are new.
        await this.AssertReadsTheSecretAsync(organization, room, stayer).ConfigureAwait(true);
        _ = await _db.Rooms.LeaveRoomAsync(organization, room, stayer).ConfigureAwait(true);
        _ = await _db.Rooms.AddRoomMembersAsync(organization, room, [stayer], _db.Now).ConfigureAwait(true);
        await this.AssertNeverReadsTheSecretAsync(organization, room, stayer).ConfigureAwait(true);

        // No operation turns a channel public today; should one appear, a reader from outside and a joiner stay behind the floor.
        await _db.ExecAdminAsync($"UPDATE room SET kind = {(short)RoomKind.PublicChannel} WHERE id = '{room.Value}'").ConfigureAwait(true);
        await this.AssertNeverReadsTheSecretAsync(organization, room, last).ConfigureAwait(true);
        _ = await _db.Rooms.JoinPublicChannelAsync(organization, room, last, _db.Now).ConfigureAwait(true);
        await this.AssertNeverReadsTheSecretAsync(organization, room, last).ConfigureAwait(true);
        await this.AssertReadsTheSecretAsync(organization, room, owner).ConfigureAwait(true);
    }

    [Fact]
    public async Task ClosedChannel_UnderTheLock_TakesNoMemberReactionPinOrSetting()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("admk", 4).ConfigureAwait(true);
        (MemberId admin, MemberId owner, MemberId outsider) = (members[0], members[1], members[3]);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, owner, [owner, members[2]]).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, owner, "before closing")).ConfigureAwait(true);
        _ = await _store.SetClosedAsync(organization, room, admin, true, _db.Now).ConfigureAwait(true);
        PostgresRoomModerationStore moderation = new(_db.Runtime);

        (IReadOnlyList<MemberId> added, _) = await _db.Rooms.AddRoomMembersAsync(organization, room, [outsider], _db.Now).ConfigureAwait(true);
        (bool joined, _) = await _db.Rooms.JoinPublicChannelAsync(organization, room, outsider, _db.Now).ConfigureAwait(true);
        MessageReactionResult reaction = await new PostgresMessageReactionStore(_db.Runtime)
            .SetReactionAsync(organization, room, sent.Message!.Id, owner, "👍", _db.Now).ConfigureAwait(true);
        MessagePinResult? pin = await new PostgresMessagePinStore(_db.Runtime)
            .SetMessagePinnedAsync(organization, room, sent.Message!.Id, owner, true, _db.Now).ConfigureAwait(true);

        Assert.Empty(added);
        Assert.False(joined);
        Assert.Equal(MessageReactionStatus.NotReactable, reaction.Status);
        Assert.Null(pin);
        Assert.Equal((OpStatus.NotFound, null), await moderation.UpdateRoomProfileAsync(organization, room, "new name", "new topic", null).ConfigureAwait(true));
        Assert.Null(await moderation.UpdateRoomManagementAsync(organization, room, RoomMemberPermissions.SendMessages, false, false, 0).ConfigureAwait(true));
        Assert.Null(await moderation.SetRoomSharingBlockedAsync(organization, room, true).ConfigureAwait(true));
        Assert.Empty(await moderation.DeleteRoomAsync(organization, room, default, _db.Now).ConfigureAwait(true));
        Assert.Null((await _db.Rooms.GetRoomAsync(organization, room).ConfigureAwait(true))!.ArchivedAt);
    }

    [Fact]
    public async Task RoomEvent_IsNeverAPinOrAReplyTarget_AndDemotionLeavesAModerator()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("adme", 3).ConfigureAwait(true);
        (MemberId admin, MemberId owner, MemberId moderator) = (members[0], members[1], members[2]);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, owner, [owner, moderator]).ConfigureAwait(true);
        _ = await _store.SetClosedAsync(organization, room, admin, true, _db.Now).ConfigureAwait(true);
        AdministeredRoomChange reopened = await _store.SetClosedAsync(organization, room, admin, false, _db.Now).ConfigureAwait(true);
        MessageId eventId = reopened.Event!.Id;

        Assert.Null(await new PostgresMessagePinStore(_db.Runtime)
            .SetMessagePinnedAsync(organization, room, eventId, owner, true, _db.Now).ConfigureAwait(true));
        ChatStoreAppendResult reply = await _db.Timeline
            .AppendMessageAsync(organization, _db.Request(room, owner, "to an event", replyTo: eventId)).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.InvalidReplyTarget, reply.Status);

        await _db.ExecAdminAsync(
            $"UPDATE room_member SET role = {(short)RoomMemberRole.Moderator} WHERE room_id = '{room.Value}' AND member_id = '{moderator.Value}'").ConfigureAwait(true);
        AdministeredRoomChange demoted = await _store.SetRoleAsync(organization, room, admin, moderator, RoomMemberRole.Member, _db.Now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, demoted.Status);
        Assert.Null(demoted.Event);
        Assert.Equal(RoomMemberRole.Moderator, (await _db.Rooms.GetRoomMemberAsync(organization, room, moderator).ConfigureAwait(true))!.Role);
        Assert.Empty(await _db.AdminRowsAsync(
            "SELECT action FROM audit_log WHERE organization_id = $1 AND action = $2",
            organization.Value,
            (short)AuditAction.RoomRoleChangedByAdministrator).ConfigureAwait(true));
    }

    private async Task<IReadOnlyList<MessageRecord>> ReadableAsync(OrganizationId organization, RoomId room, MemberId reader)
    {
        (_, IReadOnlyList<MessageRecord> history) = await _db.Timeline
            .GetRoomHistoryBeforeAsync(organization, room, reader, long.MaxValue, 50).ConfigureAwait(true);
        RoomDelta delta = await _db.Timeline.SyncRoomDeltaAsync(organization, room, reader, 0, 50).ConfigureAwait(true);
        PostgresMessageSearchStore search = new(_db.Runtime);
        IReadOnlyList<MessageRecord> inRoom = await search.SearchRoomMessagesAsync(organization, room, reader, "bi mat", null, null, null, 20).ConfigureAwait(true);
        IReadOnlyList<MessageRecord> everywhere = await search.SearchMessagesAllRoomsAsync(organization, reader, "bi mat", null, null, null, 20).ConfigureAwait(true);
        return [.. history, .. delta.Messages, .. inRoom, .. everywhere];
    }

    private async Task AssertNeverReadsTheSecretAsync(OrganizationId organization, RoomId room, MemberId reader)
    {
        Assert.DoesNotContain(await this.ReadableAsync(organization, room, reader).ConfigureAwait(true), static m => m.Body == Secret);
        Assert.DoesNotContain(
            await _db.Timeline.SyncRoomsAsync(organization, reader).ConfigureAwait(true),
            static r => r.LastMessagePreview == Secret);
    }

    private async Task AssertReadsTheSecretAsync(OrganizationId organization, RoomId room, MemberId reader)
        => Assert.Contains(await this.ReadableAsync(organization, room, reader).ConfigureAwait(true), static m => m.Body == Secret);

    [Fact]
    public async Task Members_ComeOwnersThenModeratorsThenByFoldedName()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("mord", 8).ConfigureAwait(true);
        RoomId room = await this.RoomOfAsync(
            organization,
            (members[0], "Zed", RoomMemberRole.Member),
            (members[1], "Đào", RoomMemberRole.Member),
            (members[2], "Yên", RoomMemberRole.Moderator),
            (members[3], "Vũ", RoomMemberRole.Owner),
            (members[4], "an", RoomMemberRole.Member),
            (members[5], "Bình", RoomMemberRole.Member),
            (members[6], "Ánh", RoomMemberRole.Owner),
            (members[7], "Cúc", RoomMemberRole.Moderator)).ConfigureAwait(true);

        IReadOnlyList<RoomMemberSummaryRecord> rows = await this.MembersAsync(organization, room, members[0]).ConfigureAwait(true);

        Assert.Equal(["Ánh", "Vũ", "Cúc", "Yên", "an", "Bình", "Đào", "Zed"], rows.Select(static r => r.DisplayName));
    }

    [Fact]
    public async Task Members_PageOverEqualNames_WithoutGapOrRepeat()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("mpag", 7).ConfigureAwait(true);
        RoomId room = await this.RoomOfAsync(
            organization,
            (members[0], "Lan", RoomMemberRole.Owner),
            (members[1], "Lan", RoomMemberRole.Moderator),
            (members[2], "Lan", RoomMemberRole.Member),
            (members[3], "lan", RoomMemberRole.Member),
            (members[4], "Lân", RoomMemberRole.Member),
            (members[5], "Lan", RoomMemberRole.Member),
            (members[6], "An", RoomMemberRole.Member)).ConfigureAwait(true);
        IReadOnlyList<RoomMemberSummaryRecord> all = await this.MembersAsync(organization, room, members[0]).ConfigureAwait(true);

        List<MemberId> paged = [];
        RoomMemberSummaryRecord? last = null;
        for (int page = 0; page < 10; page++)
        {
            // The store returns one row more than the page, to say that another page exists.
            IReadOnlyList<RoomMemberSummaryRecord> rows = await this.MembersAsync(organization, room, members[0], after: last, limit: 1).ConfigureAwait(true);
            if (rows.Count == 0)
            {
                break;
            }

            last = rows[0];
            paged.Add(last.MemberId);
        }

        Assert.Equal(7, paged.Count);
        Assert.Equal(all.Select(static r => r.MemberId), paged);
    }

    [Fact]
    public async Task MemberSearch_IgnoresAccentsAndCase_AndTakesLikeCharactersLiterally()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("msea", 6).ConfigureAwait(true);
        RoomId room = await this.RoomOfAsync(
            organization,
            (members[0], "Đặng Văn A", RoomMemberRole.Member),
            (members[1], "Dang Thi B", RoomMemberRole.Member),
            (members[2], "100% C", RoomMemberRole.Member),
            (members[3], "1000 D", RoomMemberRole.Member),
            (members[4], "x_y E", RoomMemberRole.Member),
            (members[5], "xzy F", RoomMemberRole.Member)).ConfigureAwait(true);
        async Task<IEnumerable<string>> FindAsync(string text)
            => (await this.MembersAsync(organization, room, members[0], text).ConfigureAwait(false)).Select(static r => r.DisplayName);

        Assert.Equal(["Dang Thi B", "Đặng Văn A"], await FindAsync("dang").ConfigureAwait(true));
        Assert.Equal(["Dang Thi B", "Đặng Văn A"], await FindAsync("ĐẶNG").ConfigureAwait(true));
        Assert.Equal(["100% C"], await FindAsync("0%").ConfigureAwait(true));
        Assert.Equal(["x_y E"], await FindAsync("x_y").ConfigureAwait(true));
        Assert.Empty(await FindAsync("\\").ConfigureAwait(true));
        // The e-mail address every seeded member has is not searched.
        string email = await _db.AdminScalarAsync<string>("SELECT email_normalized FROM member WHERE id = $1", members[0].Value).ConfigureAwait(true);
        Assert.Empty(await FindAsync(email).ConfigureAwait(true));
        // The page after a match stays inside the matches.
        RoomMemberSummaryRecord first = (await this.MembersAsync(organization, room, members[0], "dang", limit: 1).ConfigureAwait(true))[0];
        Assert.Equal(["Đặng Văn A"], (await this.MembersAsync(organization, room, members[0], "dang", first).ConfigureAwait(true)).Select(static r => r.DisplayName));
    }

    [Theory]
    [InlineData(RoomMemberRole.Owner)]
    [InlineData(RoomMemberRole.Moderator)]
    [InlineData(RoomMemberRole.Member)]
    public async Task MemberPage_AfterARowThatHasLeft_ContinuesWhereItWas(RoomMemberRole role)
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("mgon", 9).ConfigureAwait(true);
        RoomId room = await this.RoomOfAsync(
            organization,
            (members[0], "a", RoomMemberRole.Owner),
            (members[1], "b", RoomMemberRole.Owner),
            (members[2], "c", RoomMemberRole.Owner),
            (members[3], "a", RoomMemberRole.Moderator),
            (members[4], "b", RoomMemberRole.Moderator),
            (members[5], "c", RoomMemberRole.Moderator),
            (members[6], "a", RoomMemberRole.Member),
            (members[7], "b", RoomMemberRole.Member),
            (members[8], "c", RoomMemberRole.Member)).ConfigureAwait(true);
        IReadOnlyList<RoomMemberSummaryRecord> all = await this.MembersAsync(organization, room, members[0]).ConfigureAwait(true);
        // The middle one of its role: rows of the same role lie on both sides.
        RoomMemberSummaryRecord gone = all.Where(r => r.Role == role).ElementAt(1);
        IEnumerable<MemberId> expected = all.SkipWhile(r => r.MemberId != gone.MemberId).Skip(1).Select(static r => r.MemberId);
        await _db.ExecAdminAsync($"DELETE FROM room_member WHERE room_id = '{room.Value}' AND member_id = '{gone.MemberId.Value}'").ConfigureAwait(true);

        IReadOnlyList<RoomMemberSummaryRecord> next = await this.MembersAsync(organization, room, members[0], after: gone).ConfigureAwait(true);

        Assert.Equal(expected, next.Select(static r => r.MemberId));
    }

    [Fact]
    public async Task MemberSearch_StaysInsideItsOrganization_AndItsTextIsNotRecorded()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("morg", 2).ConfigureAwait(true);
        (OrganizationId other, List<MemberId> otherMembers) = await _db.SeedOrganizationAsync("mory", 2).ConfigureAwait(true);
        RoomId room = await this.RoomOfAsync(organization, (members[0], "Mai", RoomMemberRole.Owner), (members[1], "Mai", RoomMemberRole.Member)).ConfigureAwait(true);
        RoomId foreign = await this.RoomOfAsync(other, (otherMembers[0], "Mai", RoomMemberRole.Owner), (otherMembers[1], "Mai", RoomMemberRole.Member)).ConfigureAwait(true);

        Assert.Equal(
            members.Select(static m => m.Value).Order(),
            (await this.MembersAsync(organization, room, members[0], "mai").ConfigureAwait(true)).Select(static r => r.MemberId.Value).Order());
        Assert.Equal(OpStatus.NotFound, (await _store.ListMembersAsync(organization, foreign, members[0], "mai", MemberId.Empty, default, 50, _db.Now).ConfigureAwait(true)).Status);
        // A cursor naming a member of the other organization finds no name to start from.
        RoomMemberSummaryRecord stranger = (await this.MembersAsync(other, foreign, otherMembers[0]).ConfigureAwait(true))[0];
        Assert.Empty(await this.MembersAsync(organization, room, members[0], after: stranger).ConfigureAwait(true));
        // And without row-level security, so that the statement's own condition is what says so.
        PostgresRoomAdministrationStore unrestricted = new(_db.Admin);
        Assert.Empty((await unrestricted
            .ListMembersAsync(organization, room, members[0], string.Empty, stranger.MemberId, stranger.Role, 50, _db.Now)
            .ConfigureAwait(true)).Members);

        List<object?[]> audit = await _db.AdminRowsAsync(
            "SELECT coalesce(detail_json::text, '') FROM audit_log WHERE organization_id = $1 AND action = $2",
            organization.Value,
            (short)AuditAction.PrivateRoomMembersViewed).ConfigureAwait(true);
        Assert.NotEmpty(audit);
        Assert.All(audit, static r => Assert.Contains((string)r[0]!, (string[])["", "{}"]));
    }

    [Fact]
    public async Task MemberList_OfALargeRoom_ReadsThatRoomsMembershipsOnly()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("mbig", 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        RoomId larger = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        // 4999 more in the room, and 20000 in the one beside it.
        _ = await _db.AdminScalarAsync<long>(
            """
            WITH people AS (
                INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, password_hash)
                SELECT m.organization_id, gen_random_uuid(), 'Person ' || s, 'p' || s || '@big.test', m.organization_role, m.status, m.password_hash
                FROM member m, generate_series(1, 20000) AS s
                WHERE m.organization_id = $1 AND m.id = $2
                RETURNING organization_id, id, email_normalized
            ), here AS (
                INSERT INTO room_member (organization_id, room_id, member_id, role)
                SELECT organization_id, $3, id, 1 FROM people WHERE substring(email_normalized FROM 'p(\d+)@')::int < 5000
                RETURNING 1
            ), there AS (
                INSERT INTO room_member (organization_id, room_id, member_id, role)
                SELECT organization_id, $4, id, 1 FROM people
                RETURNING 1
            )
            SELECT (SELECT count(*) FROM here) + (SELECT count(*) FROM there)
            """,
            organization.Value,
            members[0].Value,
            room.Value,
            larger.Value).ConfigureAwait(true);
        await _db.ExecAdminAsync("ANALYZE member; ANALYZE room_member;").ConfigureAwait(true);
        RoomMemberSummaryRecord half = (await this.MembersAsync(organization, room, members[0], "Person 25", limit: 1).ConfigureAwait(true))[0];

        foreach ((string text, object cursor) in new (string, object)[] { (string.Empty, DBNull.Value), ("son 1", half.MemberId.Value) })
        {
            NpgsqlConnection conn = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
            await using (conn.ConfigureAwait(true))
            {
                using NpgsqlCommand explain = new("EXPLAIN (ANALYZE, FORMAT JSON) " + RoomAdministrationSql.ListMembers.TrimEnd().TrimEnd(';'), conn);
                foreach (object value in (object[])[organization.Value, room.Value, text])
                {
                    _ = explain.Parameters.AddWithValue(value);
                }

                _ = explain.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = cursor });
                _ = explain.Parameters.AddWithValue((short)1);
                _ = explain.Parameters.AddWithValue(51L);
                _ = explain.Parameters.AddWithValue(0L);
                using JsonDocument plan = JsonDocument.Parse((string)(await explain.ExecuteScalarAsync().ConfigureAwait(true))!);

                List<JsonElement> scans = [.. ScansOf(plan.RootElement[0].GetProperty("Plan"), "room_member")];
                Assert.NotEmpty(scans);
                double read = scans.Sum(static n => (n.GetProperty("Actual Rows").GetDouble()
                    + (n.TryGetProperty("Rows Removed by Filter", out JsonElement removed) ? removed.GetDouble() : 0))
                    * n.GetProperty("Actual Loops").GetDouble());
                Assert.True(read <= 5000, plan.RootElement.GetRawText());
            }
        }
    }

    [Theory]
    [InlineData(AdministeredRoomSort.Name, false)]
    [InlineData(AdministeredRoomSort.Name, true)]
    [InlineData(AdministeredRoomSort.Members, false)]
    [InlineData(AdministeredRoomSort.Members, true)]
    [InlineData(AdministeredRoomSort.LastActivity, false)]
    [InlineData(AdministeredRoomSort.LastActivity, true)]
    public async Task NumberedRoomPages_ShowEveryChannelOnceInOrder_WithTheTotal(AdministeredRoomSort sort, bool descending)
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("admp", 4).ConfigureAwait(true);
        (OrganizationId other, List<MemberId> others) = await _db.SeedOrganizationAsync("admq", 2).ConfigureAwait(true);
        _ = await _db.CreateChannelAsync(other, RoomKind.PublicChannel, others[0], [others[0]]).ConfigureAwait(true);
        List<(RoomId Id, string Name, int Members, int Day)> seeded = [];
        for (int i = 0; i < 14; i++)
        {
            int size = 1 + (i % 3);
            RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], [.. members.Take(size)]).ConfigureAwait(true);
            string name = i % 2 == 0 ? "kenhaa" : "kenhbb";
            await this.RenameAsync(room, name).ConfigureAwait(true);
            await _db.ExecAdminAsync($"UPDATE room SET created_at = timestamptz '2026-01-01 00:00:00Z' + make_interval(days => {i % 4}) WHERE id = '{room.Value}'").ConfigureAwait(true);
            seeded.Add((room, name, size, i % 4));
        }

        IOrderedEnumerable<(RoomId Id, string Name, int Members, int Day)> expected = sort switch
        {
            AdministeredRoomSort.Members => descending ? seeded.OrderByDescending(static r => r.Members) : seeded.OrderBy(static r => r.Members),
            AdministeredRoomSort.LastActivity => descending ? seeded.OrderByDescending(static r => r.Day) : seeded.OrderBy(static r => r.Day),
            AdministeredRoomSort.Name => descending ? seeded.OrderByDescending(static r => r.Name, StringComparer.Ordinal) : seeded.OrderBy(static r => r.Name, StringComparer.Ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(sort)),
        };
        IEnumerable<RoomId> order = expected
            .ThenBy(static r => r.Name, sort == AdministeredRoomSort.Name && descending ? Comparer<string>.Create(static (a, b) => 0) : StringComparer.Ordinal)
            .ThenBy(static r => r.Id.Value.ToString(), StringComparer.Ordinal)
            .Select(static r => r.Id);
        List<RoomId> listed = [];
        for (int offset = 0; offset < seeded.Count; offset += 3)
        {
            AdministeredRoomPage page = await _store.ListRoomsAsync(organization, this.Numbered(offset, 3) with { Sort = sort, Descending = descending }).ConfigureAwait(true);
            listed.AddRange(page.Rooms.Take(3).Select(static r => r.RoomId));
            Assert.Equal(new PageTotal(seeded.Count, false), page.Total);
        }

        Assert.Equal(order, listed);
        AdministeredRoomPage past = await _store.ListRoomsAsync(organization, this.Numbered(99, 3)).ConfigureAwait(true);
        Assert.Empty(past.Rooms);
        Assert.Equal(new PageTotal(seeded.Count, false), past.Total);
        Assert.Equal(new PageTotal(5, true), (await _store.ListRoomsAsync(organization, this.Numbered(0, 3) with { CountCap = 5 }).ConfigureAwait(true)).Total);
    }

    [Fact]
    public async Task NumberedMemberPages_HoldEveryMemberOnce_WithTheTotal()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("admn", 9).ConfigureAwait(true);
        RoomId room = await this.RoomOfAsync(
            organization,
            [.. members.Select((m, i) => (m, i % 2 == 0 ? "An" : "Binh", i < 2 ? RoomMemberRole.Owner : RoomMemberRole.Member))]).ConfigureAwait(true);

        IReadOnlyList<RoomMemberSummaryRecord> all = await this.MembersAsync(organization, room, members[0]).ConfigureAwait(true);
        List<MemberId> paged = [];
        for (int offset = 0; offset < all.Count; offset += 4)
        {
            (OpStatus status, IReadOnlyList<RoomMemberSummaryRecord> rows, PageTotal total) = await _store
                .ListMembersAsync(organization, room, members[0], string.Empty, MemberId.Empty, default, 4, _db.Now, offset)
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal(new PageTotal(all.Count, false), total);
            paged.AddRange(rows.Take(4).Select(static r => r.MemberId));
        }

        Assert.Equal(all.Select(static r => r.MemberId), paged);
    }

    private static IEnumerable<JsonElement> ScansOf(JsonElement node, string relation)
    {
        if (node.TryGetProperty("Relation Name", out JsonElement name) && name.GetString() == relation)
        {
            yield return node;
        }

        if (node.TryGetProperty("Plans", out JsonElement plans))
        {
            foreach (JsonElement found in plans.EnumerateArray().SelectMany(child => ScansOf(child, relation)))
            {
                yield return found;
            }
        }
    }

    // A private channel holding exactly these people under these names and roles.
    private async Task<RoomId> RoomOfAsync(OrganizationId organization, params (MemberId Id, string Name, RoomMemberRole Role)[] people)
    {
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, people[0].Id, [.. people.Select(static p => p.Id)]).ConfigureAwait(false);
        foreach ((MemberId id, string name, RoomMemberRole role) in people)
        {
            await _db.ExecAdminAsync($"UPDATE member SET display_name = '{name}' WHERE id = '{id.Value}'").ConfigureAwait(false);
            await _db.ExecAdminAsync($"UPDATE room_member SET role = {(short)role} WHERE room_id = '{room.Value}' AND member_id = '{id.Value}'").ConfigureAwait(false);
        }

        return room;
    }

    private async Task<IReadOnlyList<RoomMemberSummaryRecord>> MembersAsync(
        OrganizationId organization,
        RoomId room,
        MemberId actor,
        string text = "",
        RoomMemberSummaryRecord? after = null,
        int limit = 50)
    {
        (OpStatus status, IReadOnlyList<RoomMemberSummaryRecord> rows, _) = await _store
            .ListMembersAsync(organization, room, actor, text, after?.MemberId ?? MemberId.Empty, after?.Role ?? default, limit, _db.Now)
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, status);
        return rows;
    }

    private AdministeredRoomQuery Numbered(int offset, int size)
        => new(string.Empty, AdministeredRoomKindFilter.Any, AdministeredRoomFilter.None, RoomId.Empty, size, _db.Now.AddDays(-90)) { Numbered = true, Offset = offset };

    private Task RenameAsync(RoomId room, string name)
        => _db.ExecAdminAsync($"UPDATE room SET name = '{name}' WHERE id = '{room.Value}'");

    private async Task<IReadOnlyList<AdministeredRoomRecord>> ListAsync(
        OrganizationId organization,
        string name = "",
        AdministeredRoomKindFilter kind = AdministeredRoomKindFilter.Any,
        AdministeredRoomFilter filter = AdministeredRoomFilter.None,
        RoomId after = default)
        => (await _store.ListRoomsAsync(organization, new AdministeredRoomQuery(name, kind, filter, after, 50, _db.Now.AddDays(-90))).ConfigureAwait(false)).Rooms;

    private async Task<List<RoomId>> IdsAsync(
        OrganizationId organization,
        string name = "",
        AdministeredRoomKindFilter kind = AdministeredRoomKindFilter.Any,
        AdministeredRoomFilter filter = AdministeredRoomFilter.None,
        RoomId after = default)
        => [.. (await this.ListAsync(organization, name, kind, filter, after).ConfigureAwait(false)).Select(static r => r.RoomId)];
}
