// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat;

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
        RETURNING member_id;
        """;

    internal const string UpdateRoomNotifyLevel = """
        UPDATE room_member
        SET notify_level = $4
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3
        RETURNING member_id;
        """;

    // Held until commit, so that the statement that recounts takes its snapshot after any send that mentions the member:
    // a count inside the statement that waits for this row would miss it. No row for a non-member.
    internal const string LockRoomMember = """
        SELECT cleared_before_seq
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3
        FOR UPDATE;
        """;

    // Mentions above the member's read and cleared positions that the member has not hidden. $4 is a cleared position
    // that is being written, $5 a message that is being hidden; both rows are not visible to this statement yet.
    private const string CountOwnMentions = """
        SELECT count(*)::integer
        FROM message_mention mm
        JOIN message m
          ON m.organization_id = mm.organization_id
         AND m.room_id = mm.room_id
         AND m.seq = mm.seq
        WHERE mm.organization_id = rm.organization_id
          AND mm.room_id = rm.room_id
          AND mm.member_id = rm.member_id
          AND m.recalled_at IS NULL
          AND (m.expires_at IS NULL OR m.expires_at > now())
          AND NOT EXISTS (
              SELECT 1 FROM message_hidden mh
              WHERE mh.organization_id = m.organization_id AND mh.member_id = rm.member_id AND mh.message_id = m.id
          )
        """;

    // Run after LockRoomMember.
    internal const string ClearRoomHistory = $"""
        UPDATE room_member rm
        SET cleared_before_seq = GREATEST(rm.cleared_before_seq, $4),
            mention_count = (
                {CountOwnMentions}
                  AND mm.seq > GREATEST(rm.last_read_seq, rm.cleared_before_seq, $4)
            )
        WHERE rm.organization_id = $1 AND rm.room_id = $2 AND rm.member_id = $3;
        """;

    // Run after LockRoomMember. One row when the message is in the room: whether this call hid it.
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
                {CountOwnMentions}
                  AND mm.seq > GREATEST(rm.last_read_seq, rm.cleared_before_seq)
                  AND m.id <> $4::uuid
            )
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
               r.meta_ver,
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
