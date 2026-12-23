// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat;
using Xunit;

namespace Nx.Application.Tests;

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

        _ = await _store.ListMembersAsync(organization, room, admin, MemberId.Empty, 50, _db.Now).ConfigureAwait(true);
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

        Assert.Equal([staffRoom, classRoom, ownerless], await this.IdsAsync(organization, admin).ConfigureAwait(true));
        Assert.Equal([classRoom], await this.IdsAsync(organization, admin, "lop 10a").ConfigureAwait(true));
        Assert.Equal([staffRoom], await this.IdsAsync(organization, admin, "GIAO VIEN").ConfigureAwait(true));
        // A wildcard of LIKE is an ordinary character in a name.
        Assert.Equal([ownerless], await this.IdsAsync(organization, admin, "50%").ConfigureAwait(true));
        Assert.Empty(await this.IdsAsync(organization, admin, "_").ConfigureAwait(true));
        Assert.Equal([classRoom], await this.IdsAsync(organization, admin, kind: AdministeredRoomKindFilter.Private).ConfigureAwait(true));
        Assert.Equal([ownerless], await this.IdsAsync(organization, admin, filter: AdministeredRoomFilter.WithoutOwner).ConfigureAwait(true));
        Assert.Equal([staffRoom], await this.IdsAsync(organization, admin, filter: AdministeredRoomFilter.Inactive).ConfigureAwait(true));
        Assert.Equal([classRoom], await this.IdsAsync(organization, admin, filter: AdministeredRoomFilter.Closed).ConfigureAwait(true));
        Assert.Equal([classRoom, ownerless], await this.IdsAsync(organization, admin, after: staffRoom).ConfigureAwait(true));
        Assert.Equal([foreign], await this.IdsAsync(other, otherMembers[0]).ConfigureAwait(true));

        AdministeredRoomRecord first = (await this.ListAsync(organization, owner).ConfigureAwait(true)).First(r => r.RoomId == classRoom);
        Assert.Equal(1, first.OwnerCount);
        _ = Assert.Single(first.OwnerNames);
        Assert.True(first.IsCallerMember);
        Assert.True(first.IsClosed);
    }

    [Fact]
    public async Task AnotherOrganization_CanNeitherReadNorChangeARoom()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("admx", 3).ConfigureAwait(true);
        (OrganizationId other, List<MemberId> otherMembers) = await _db.SeedOrganizationAsync("admy", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], [members[0], members[1]]).ConfigureAwait(true);
        MemberId stranger = otherMembers[0];

        Assert.Equal(OpStatus.NotFound, (await _store.ListMembersAsync(other, room, stranger, MemberId.Empty, 50, _db.Now).ConfigureAwait(true)).Status);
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
        (bool joined, _, _) = await _db.Rooms.JoinPublicChannelAsync(organization, room, outsider, _db.Now).ConfigureAwait(true);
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
        Assert.Empty(await moderation.DeleteRoomAsync(organization, room, _db.Now).ConfigureAwait(true));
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

    private Task RenameAsync(RoomId room, string name)
        => _db.ExecAdminAsync($"UPDATE room SET name = '{name}' WHERE id = '{room.Value}'");

    private Task<IReadOnlyList<AdministeredRoomRecord>> ListAsync(
        OrganizationId organization,
        MemberId caller,
        string name = "",
        AdministeredRoomKindFilter kind = AdministeredRoomKindFilter.Any,
        AdministeredRoomFilter filter = AdministeredRoomFilter.None,
        RoomId after = default)
        => _store.ListRoomsAsync(organization, caller, new AdministeredRoomQuery(name, kind, filter, after, 50, _db.Now.AddDays(-90)));

    private async Task<List<RoomId>> IdsAsync(
        OrganizationId organization,
        MemberId caller,
        string name = "",
        AdministeredRoomKindFilter kind = AdministeredRoomKindFilter.Any,
        AdministeredRoomFilter filter = AdministeredRoomFilter.None,
        RoomId after = default)
        => [.. (await this.ListAsync(organization, caller, name, kind, filter, after).ConfigureAwait(false)).Select(static r => r.RoomId)];
}
