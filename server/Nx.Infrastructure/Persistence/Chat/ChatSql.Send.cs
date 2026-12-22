// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat;

internal static partial class ChatSql
{
    internal const string GetMemberStatuses = """
        SELECT id, status
        FROM member
        WHERE organization_id = $1 AND id = ANY($2::uuid[]);
        """;

    internal const string GetDirectMessageAllowedForRoom = $"""
        SELECT (EXISTS (
                    SELECT 1
                    FROM friendship f
                    WHERE f.organization_id = r.organization_id
                      AND f.member_low_id = LEAST($3::uuid, p.peer)
                      AND f.member_high_id = GREATEST($3::uuid, p.peer)
                ) OR COALESCE((
                    SELECT m.allow_stranger_messages
                    FROM member m
                    WHERE m.organization_id = r.organization_id AND m.id = p.peer
                ), false))
        FROM room r
        CROSS JOIN LATERAL (SELECT CASE WHEN r.dm_low = $3::uuid THEN r.dm_high ELSE r.dm_low END AS peer) p
        WHERE r.organization_id = $1 AND r.id = $2 AND r.kind = {RoomKindDirect};
        """;

    internal const string LockRoomRowForSend = """
        SELECT kind, last_seq, post_policy, archived_at, member_permissions, disappearing_seconds
        FROM room
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    // Runs as its own batch command after the room lock command, so READ COMMITTED gives it a fresh snapshot
    // that sees any membership change committed while the lock was awaited.
    internal const string GetSenderRoleForSend = """
        SELECT role
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3;
        """;

    // Only what MessageFanOutPlan reads: it runs under the room lock, once per member of the room.
    internal const string ListRoomMembersForFanOut = """
        SELECT member_id, notify_level, muted_until
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2;
        """;

    internal const string AllocateSeqAndInsertMessage = """
        WITH next AS (
            UPDATE room
            SET last_seq = last_seq + 1
            WHERE organization_id = $1 AND id = $3
            RETURNING last_seq
        )
        INSERT INTO message (
            organization_id, id, room_id, seq, mod_seq, sender_id, client_msg_id, kind, reply_to_message_id,
            body, mention_all, created_at, expires_at, attachment_object_id, attachment_file_name,
            attachment_content_type, attachment_size_bytes, attachment_width, attachment_height)
        SELECT $1, $2, $3, next.last_seq, next.last_seq, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17
        FROM next
        RETURNING seq;
        """;

    internal const string FanOutMessage = """
        WITH mention_rows AS (
            INSERT INTO message_mention (organization_id, room_id, seq, member_id, created_at)
            SELECT $1, $2, $3, m, $4
            FROM unnest($5::uuid[]) AS m
            ON CONFLICT (organization_id, room_id, seq, member_id) DO NOTHING
            RETURNING 1
        ),
        bump AS (
            UPDATE room_member
            SET mention_count = mention_count + 1
            WHERE organization_id = $1 AND room_id = $2 AND member_id = ANY($5::uuid[])
            RETURNING 1
        )
        INSERT INTO notification_outbox (organization_id, id, member_id, room_id, seq, reason, attempts, due_at)
        SELECT $1, u.id, u.member_id, $2, $3, u.reason, 0, $4
        FROM unnest($6::uuid[], $7::uuid[], $8::smallint[]) AS u(id, member_id, reason);
        """;
}
