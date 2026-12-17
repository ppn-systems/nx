// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Infrastructure.Persistence;

internal static class ChatSql
{
    internal const string GetRoom = """
        SELECT organization_id, id, kind, name, topic, dm_low, dm_high, last_seq, meta_ver, member_count, post_policy, managed_source, legal_hold, created_by, created_at, archived_at
        FROM room
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string GetRoomMember = """
        SELECT organization_id, room_id, member_id, role, joined_at, joined_seq, last_read_seq, mention_count, notify_level, muted_until
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3;
        """;

    internal const string ListRoomMembers = """
        SELECT organization_id, room_id, member_id, role, joined_at, joined_seq, last_read_seq, mention_count, notify_level, muted_until
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2;
        """;

    internal const string ListMemberRoomIds = """
        SELECT room_id
        FROM room_member
        WHERE organization_id = $1 AND member_id = $2;
        """;

    internal const string TryInsertDirectRoom = """
        INSERT INTO room (organization_id, id, kind, dm_low, dm_high, last_seq, meta_ver, member_count, post_policy, legal_hold, created_by, created_at)
        VALUES ($1, $2, 1, $3, $4, 0, 1, 2, 0, false, $5, $6)
        ON CONFLICT (organization_id, dm_low, dm_high) WHERE kind = 1 DO NOTHING
        RETURNING organization_id, id, kind, name, topic, dm_low, dm_high, last_seq, meta_ver, member_count, post_policy, managed_source, legal_hold, created_by, created_at, archived_at;
        """;

    internal const string GetDirectRoomByPair = """
        SELECT organization_id, id, kind, name, topic, dm_low, dm_high, last_seq, meta_ver, member_count, post_policy, managed_source, legal_hold, created_by, created_at, archived_at
        FROM room
        WHERE organization_id = $1 AND kind = 1 AND dm_low = $2 AND dm_high = $3;
        """;

    internal const string InsertChannel = """
        INSERT INTO room (organization_id, id, kind, name, topic, last_seq, meta_ver, member_count, post_policy, managed_source, legal_hold, created_by, created_at)
        VALUES ($1, $2, $3, $4, $5, 0, $6, $7, $8, $9, false, $10, $11)
        RETURNING organization_id, id, kind, name, topic, dm_low, dm_high, last_seq, meta_ver, member_count, post_policy, managed_source, legal_hold, created_by, created_at, archived_at;
        """;

    internal const string InsertRoomMemberOnConflictDoNothing = """
        INSERT INTO room_member (organization_id, room_id, member_id, role, joined_at, joined_seq, last_read_seq, mention_count, notify_level)
        VALUES ($1, $2, $3, $4, $5, $6, $7, 0, $8)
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

    internal const string FindMessageByIdempotency = """
        SELECT organization_id, id, room_id, seq, mod_seq, sender_id, client_msg_id, kind, reply_to_message_id, body, mention_all, created_at, edited_at, recalled_at
        FROM message
        WHERE organization_id = $1 AND sender_id = $2 AND client_msg_id = $3;
        """;

    internal const string LockRoomForSend = """
        SELECT kind, last_seq, post_policy, archived_at
        FROM room
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    internal const string GetMessageSenderForReply = """
        SELECT sender_id
        FROM message
        WHERE organization_id = $1 AND room_id = $2 AND id = $3;
        """;

    internal const string AllocateNextRoomSeq = """
        UPDATE room
        SET last_seq = last_seq + 1
        WHERE organization_id = $1 AND id = $2
        RETURNING last_seq;
        """;

    internal const string InsertMessage = """
        INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, client_msg_id, kind, reply_to_message_id, body, mention_all, created_at)
        VALUES ($1, $2, $3, $4, $4, $5, $6, $7, $8, $9, $10, $11);
        """;

    internal const string InsertMessageMention = """
        INSERT INTO message_mention (organization_id, room_id, seq, member_id, created_at)
        VALUES ($1, $2, $3, $4, $5)
        ON CONFLICT (organization_id, room_id, seq, member_id) DO NOTHING;
        """;

    internal const string IncrementMemberMentionCount = """
        UPDATE room_member
        SET mention_count = mention_count + 1
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3;
        """;

    internal const string InsertNotificationOutbox = """
        INSERT INTO notification_outbox (organization_id, id, member_id, room_id, seq, reason, attempts, due_at)
        VALUES ($1, $2, $3, $4, $5, $6, 0, $7);
        """;

    internal const string ListMessageMentionsForSeqs = """
        SELECT seq, member_id
        FROM message_mention
        WHERE organization_id = $1 AND room_id = $2 AND seq = ANY($3)
        ORDER BY seq, member_id;
        """;

    internal const string MarkRoomRead = """
        UPDATE room_member rm
        SET last_read_seq = GREATEST(rm.last_read_seq, LEAST($4, r.last_seq)),
            mention_count = (
                SELECT count(*)::integer
                FROM message_mention mm
                WHERE mm.organization_id = rm.organization_id
                  AND mm.room_id = rm.room_id
                  AND mm.member_id = rm.member_id
                  AND mm.seq > GREATEST(rm.last_read_seq, LEAST($4, r.last_seq))
            )
        FROM room r
        WHERE rm.organization_id = $1
          AND rm.room_id = $2
          AND rm.member_id = $3
          AND r.organization_id = rm.organization_id
          AND r.id = rm.room_id
        RETURNING rm.last_read_seq, rm.mention_count;
        """;

    internal const string SyncRooms = """
        SELECT rm.room_id,
               r.kind,
               coalesce(r.name, '') AS room_name,
               coalesce(r.topic, '') AS room_topic,
               CASE WHEN r.kind = 1 THEN CASE WHEN r.dm_low = $2 THEN r.dm_high ELSE r.dm_low END ELSE NULL END AS peer_member_id,
               r.last_seq,
               r.meta_ver,
               r.member_count,
               rm.role,
               rm.last_read_seq,
               rm.mention_count,
               (
                   SELECT count(*)::integer FROM (
                       SELECT 1
                       FROM message m
                       WHERE m.organization_id = rm.organization_id
                         AND m.room_id = rm.room_id
                         AND m.seq > rm.last_read_seq
                         AND m.kind = 0
                         AND m.recalled_at IS NULL
                         AND m.sender_id <> rm.member_id
                       LIMIT 100
                   ) unread_sub
               ) AS unread_capped,
               (
                   SELECT count(*)::integer FROM (
                       SELECT 1
                       FROM message m
                       WHERE m.organization_id = rm.organization_id
                         AND m.room_id = rm.room_id
                         AND m.seq > rm.last_read_seq
                         AND m.mention_all
                         AND m.recalled_at IS NULL
                         AND m.sender_id <> rm.member_id
                       LIMIT 100
                   ) all_sub
               ) AS all_mentions_capped
        FROM room_member rm
        JOIN room r ON r.organization_id = rm.organization_id AND r.id = rm.room_id
        WHERE rm.organization_id = $1 AND rm.member_id = $2 AND r.archived_at IS NULL
        ORDER BY r.last_seq DESC, rm.room_id ASC;
        """;

    internal const string GetRoomHeadSeq = """
        SELECT last_seq
        FROM room
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string SyncRoomDelta = """
        SELECT organization_id, id, room_id, seq, mod_seq, sender_id, client_msg_id, kind, reply_to_message_id,
               CASE WHEN recalled_at IS NOT NULL THEN NULL ELSE body END AS body,
               mention_all, created_at, edited_at, recalled_at
        FROM message
        WHERE organization_id = $1 AND room_id = $2 AND mod_seq > $3
        ORDER BY mod_seq ASC
        LIMIT $4;
        """;

    internal const string GetNewestRoomMessages = """
        SELECT organization_id, id, room_id, seq, mod_seq, sender_id, client_msg_id, kind, reply_to_message_id,
               CASE WHEN recalled_at IS NOT NULL THEN NULL ELSE body END AS body,
               mention_all, created_at, edited_at, recalled_at
        FROM message
        WHERE organization_id = $1 AND room_id = $2
        ORDER BY seq DESC
        LIMIT $3;
        """;

    internal const string GetRoomHistoryBefore = """
        SELECT organization_id, id, room_id, seq, mod_seq, sender_id, client_msg_id, kind, reply_to_message_id,
               CASE WHEN recalled_at IS NOT NULL THEN NULL ELSE body END AS body,
               mention_all, created_at, edited_at, recalled_at
        FROM message
        WHERE organization_id = $1 AND room_id = $2 AND seq < $3
        ORDER BY seq DESC
        LIMIT $4;
        """;

    internal const string ListNotificationOutbox = """
        SELECT organization_id, id, member_id, room_id, seq, reason, attempts, due_at
        FROM notification_outbox
        WHERE organization_id = $1
        ORDER BY due_at ASC, id ASC
        LIMIT $2;
        """;
}
