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

    internal const string ListRoomMembers = $"""
        SELECT {RoomMemberColumns}
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2;
        """;

    internal const string InsertRoomMemberOnConflictDoNothing = """
        INSERT INTO room_member (organization_id, room_id, member_id, role, joined_at, joined_seq, last_read_seq, mention_count, notify_level)
        VALUES ($1, $2, $3, $4, $5, $6, $7, 0, $8)
        ON CONFLICT (organization_id, room_id, member_id) DO NOTHING
        RETURNING member_id;
        """;

    internal const string InsertRoomMembersOnConflictDoNothing = """
        INSERT INTO room_member (organization_id, room_id, member_id, role, joined_at, joined_seq, last_read_seq, mention_count, notify_level)
        SELECT $1::uuid, $2::uuid, u.member_id, u.role, u.joined_at, u.joined_seq, u.last_read_seq, 0, u.notify_level
        FROM unnest($3::uuid[], $4::smallint[], $5::timestamptz[], $6::bigint[], $7::bigint[], $8::smallint[])
             WITH ORDINALITY AS u(member_id, role, joined_at, joined_seq, last_read_seq, notify_level, ord)
        ORDER BY u.ord
        ON CONFLICT (organization_id, room_id, member_id) DO NOTHING
        RETURNING member_id;
        """;

    internal const string LockRoomForMembershipChange = """
        SELECT last_seq, meta_ver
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

    internal const string AllocateNextRoomSeq = """
        UPDATE room
        SET last_seq = last_seq + 1
        WHERE organization_id = $1 AND id = $2
        RETURNING last_seq;
        """;
}
