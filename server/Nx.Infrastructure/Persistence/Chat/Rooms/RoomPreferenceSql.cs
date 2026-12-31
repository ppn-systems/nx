// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Infrastructure.Persistence.Chat.Messages;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat.Rooms;

/// <summary>A member's own settings and history view of a room, and the groups shared with a peer.</summary>
internal static class RoomPreferenceSql
{
    internal const string UpdateRoomPreference = """
        UPDATE room_member
        SET is_pinned = $4,
            pinned_at = $5,
            muted_until = $6,
            is_hidden = $7
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3
          AND (SELECT archived_at FROM room WHERE organization_id = $1 AND id = $2) IS NULL
        RETURNING member_id;
        """;

    internal const string UpdateRoomNotifyLevel = """
        UPDATE room_member
        SET notify_level = $4
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3
          AND (SELECT archived_at FROM room WHERE organization_id = $1 AND id = $2) IS NULL
        RETURNING member_id;
        """;

    // Held until commit, so that the statement that recounts takes its snapshot after any send that mentions the member:
    // a count inside the statement that waits for this row would miss it. No row for a non-member.
    // Mark-read and clear take this row first and lock no other row after it, so they cannot deadlock with a send (room,
    // message, member rows), a recall (room, message, member rows in key order) or the retention purge (which never waits for a
    // member row). Hide also needs the message row, which the foreign key of message_hidden locks FOR KEY SHARE and a recall
    // holds FOR UPDATE before it locks member rows; so hide takes it first (LockMessageForHide): message, then member row.
    // Last, the other foreign key of message_hidden locks the member (table member) FOR KEY SHARE; nothing that holds that row
    // waits for a message or a room_member row.
    internal const string LockRoomMember = """
        SELECT cleared_before_seq
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3
        FOR UPDATE;
        """;

    // LockRoomMember for the hide and the clear, which have no access guard before them: no row for a deleted room either.
    internal const string LockMemberOfLiveRoom = """
        SELECT cleared_before_seq
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3
          AND (SELECT archived_at FROM room WHERE organization_id = $1 AND id = $2) IS NULL
        FOR UPDATE;
        """;

    // Run before LockRoomMember, with the lock the foreign key would take later. No row when the message is not in the room.
    internal const string LockMessageForHide = """
        SELECT id
        FROM message
        WHERE organization_id = $1 AND room_id = $2 AND id = $3
        FOR KEY SHARE;
        """;

    // Run after LockMemberOfLiveRoom. $4 is the cleared position that is being written.
    internal const string ClearRoomHistory = $"""
        UPDATE room_member rm
        SET cleared_before_seq = GREATEST(rm.cleared_before_seq, $4),
            mention_count = (
                SELECT count(*)::integer
                {MentionCountSqlColumns.CountedMentions}
                  AND mm.seq > $4
            )
        FROM (SELECT now() AS at) AS clock
        WHERE rm.organization_id = $1 AND rm.room_id = $2 AND rm.member_id = $3;
        """;

    // Run after LockMessageForHide and LockMemberOfLiveRoom. One row when the message is in the room: whether this call hid it.
    internal const string HideMessageForMember = $"""
        WITH target AS (
            SELECT m.organization_id, m.room_id, m.id
            FROM message m
            WHERE m.organization_id = $1::uuid AND m.room_id = $2::uuid AND m.id = $4::uuid
        ),
        ins AS (
            INSERT INTO message_hidden (organization_id, room_id, message_id, member_id, hidden_at)
            SELECT organization_id, room_id, id, $3::uuid, $5::timestamptz FROM target
            ON CONFLICT DO NOTHING
            RETURNING 1
        ),
        recount AS (
            UPDATE room_member rm
            SET mention_count = (
                SELECT count(*)::integer
                {MentionCountSqlColumns.CountedMentions}
                  AND m.id <> $4::uuid
            )
            FROM (SELECT now() AS at) AS clock
            WHERE rm.organization_id = $1::uuid AND rm.room_id = $2::uuid AND rm.member_id = $3::uuid
              AND EXISTS (SELECT 1 FROM ins)
        )
        SELECT EXISTS (SELECT 1 FROM ins) FROM target LIMIT 1;
        """;

    internal const string ListMutualGroups = $"""
        SELECT r.id,
               r.kind,
               coalesce(r.name, '') AS room_name,
               coalesce(r.topic, '') AS room_topic,
               r.last_seq,
               r.member_count,
               rm_self.role,
               rm_self.last_read_seq,
               rm_self.mention_count,
               r.avatar_object_id,
               rm_self.is_pinned,
               rm_self.muted_until,
               rm_self.is_hidden,
               r.member_permissions,
               r.highlight_admin_messages,
               r.allow_new_member_history,
               r.disappearing_seconds,
               rm_self.notify_level,
               r.sharing_blocked
        FROM room r
        INNER JOIN room_member rm_self
            ON rm_self.organization_id = r.organization_id AND rm_self.room_id = r.id AND rm_self.member_id = $2
        INNER JOIN room_member rm_peer
            ON rm_peer.organization_id = r.organization_id AND rm_peer.room_id = r.id AND rm_peer.member_id = $3
        WHERE r.organization_id = $1
          AND r.archived_at IS NULL
          AND r.kind <> {RoomKindDirect}
        ORDER BY r.last_seq DESC, r.id ASC;
        """;
}
