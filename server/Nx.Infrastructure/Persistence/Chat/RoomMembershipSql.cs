// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.Chat.ChatSqlColumns;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>Room membership changes and reads, with the room counters they move.</summary>
internal static class RoomMembershipSql
{
    internal const string GetRoomMember = $"""
        SELECT {RoomMemberColumns}
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3;
        """;

    // GetRoomMember for a read that has no access guard before it: no row for a deleted room either.
    internal const string GetLiveRoomMember = $"""
        SELECT {RoomMemberColumns}
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3
          AND (SELECT archived_at FROM room WHERE organization_id = $1 AND id = $2) IS NULL;
        """;

    // GetLiveRoomMember with the file-cleared column last: one read for the link to a file of the room.
    internal const string GetLiveRoomMemberForFile = $"""
        SELECT {RoomMemberColumns},
               {FileClearedSqlColumns.FileCleared}
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3
          AND (SELECT archived_at FROM room WHERE organization_id = $1 AND id = $2) IS NULL;
        """;

    internal const string ListRoomMembers = $"""
        SELECT {RoomMemberColumns}
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2;
        """;

    internal const string ListRoomReadCursors = """
        SELECT member_id, last_read_seq
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2;
        """;

    // cleared_before_seq comes from the room row in the same statement as the insert, so a new member never sees, not even between two
    // transactions, what a room without history for new members holds, or anything at or below the room's history floor. Callers that add to an existing room lock that row first, so no send
    // can commit in between; a room created in the same transaction has last_seq 0.
    internal const string InsertRoomMemberOnConflictDoNothing = """
        INSERT INTO room_member (organization_id, room_id, member_id, role, joined_at, joined_seq, last_read_seq, mention_count, notify_level, cleared_before_seq)
        SELECT r.organization_id, r.id, $3::uuid, $4::smallint, $5::timestamptz, $6::bigint, $7::bigint, 0, $8::smallint,
               GREATEST(r.history_floor_seq, CASE WHEN r.allow_new_member_history THEN 0 ELSE r.last_seq END)
        FROM room r
        WHERE r.organization_id = $1 AND r.id = $2
        ON CONFLICT (organization_id, room_id, member_id) DO NOTHING
        RETURNING member_id;
        """;

    internal const string InsertRoomMembersOnConflictDoNothing = """
        INSERT INTO room_member (organization_id, room_id, member_id, role, joined_at, joined_seq, last_read_seq, mention_count, notify_level, cleared_before_seq)
        SELECT r.organization_id, r.id, u.member_id, u.role, u.joined_at, u.joined_seq, u.last_read_seq, 0, u.notify_level,
               GREATEST(r.history_floor_seq, CASE WHEN r.allow_new_member_history THEN 0 ELSE r.last_seq END)
        FROM unnest($3::uuid[], $4::smallint[], $5::timestamptz[], $6::bigint[], $7::bigint[], $8::smallint[])
             WITH ORDINALITY AS u(member_id, role, joined_at, joined_seq, last_read_seq, notify_level, ord)
        JOIN room r
          ON r.organization_id = $1::uuid
         AND r.id = $2::uuid
        ORDER BY u.ord
        ON CONFLICT (organization_id, room_id, member_id) DO NOTHING
        RETURNING member_id;
        """;

    internal const string LockRoomForMembershipChange = """
        -- The third column: the room takes no newcomer. A deletion that held this lock first is seen here.
        SELECT last_seq, meta_ver, closed_at IS NOT NULL OR archived_at IS NOT NULL
        FROM room
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    internal const string IncrementRoomMemberCount = """
        UPDATE room
        SET member_count = member_count + $3
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string DeleteRoomMember = """
        DELETE FROM room_member
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3
        RETURNING member_id;
        """;

    internal const string DecrementRoomMemberCount = """
        UPDATE room
        SET member_count = GREATEST(0, member_count - 1)
        WHERE organization_id = $1 AND id = $2;
        """;
}
