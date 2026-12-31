// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.Chat.ChatSqlColumns;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat.Messages;

/// <summary>Room sync, history paging and the read position.</summary>
internal static class RoomTimelineSql
{
    internal const string FindMessageByIdempotency = $"""
        SELECT {MessageColumns}
        FROM message
        WHERE organization_id = $1 AND sender_id = $2 AND client_msg_id = $3;
        """;

    // Run after RoomPreferenceSql.LockRoomMember, in the same transaction, so that the count's snapshot is taken after any send
    // that mentions the member; the lock order is written there.
    internal const string MarkRoomRead = $"""
        UPDATE room_member rm
        SET last_read_seq = GREATEST(rm.last_read_seq, LEAST($4, r.last_seq)),
            mention_count = (
                SELECT count(*)::integer
                {MentionCountSqlColumns.CountedMentions}
                  AND mm.seq > LEAST($4, r.last_seq)
            )
        FROM room r,
             (SELECT now() AS at) AS clock
        WHERE rm.organization_id = $1
          AND rm.room_id = $2
          AND rm.member_id = $3
          AND r.organization_id = rm.organization_id
          AND r.id = rm.room_id
        RETURNING rm.last_read_seq, rm.mention_count;
        """;

    // The messages of a room that the list counts as unread, before what the member deleted for themselves.
    private const string UnreadCandidates = $"""
        FROM message m
        WHERE m.organization_id = rm.organization_id
          AND m.room_id = rm.room_id
          AND m.seq > GREATEST(rm.last_read_seq, rm.cleared_before_seq)
          AND m.kind = {MessageKindUser}
          AND m.recalled_at IS NULL
          AND (m.expires_at IS NULL OR m.expires_at > now())
          AND m.sender_id <> rm.member_id
        """;

    private const string AllMentionCandidates = """
        FROM message m
        WHERE m.organization_id = rm.organization_id
          AND m.room_id = rm.room_id
          AND m.seq > GREATEST(rm.last_read_seq, rm.cleared_before_seq)
          AND m.mention_all
          AND m.recalled_at IS NULL
          AND (m.expires_at IS NULL OR m.expires_at > now())
          AND m.sender_id <> rm.member_id
        """;

    // Read once per statement.
    private const string MemberHidSomething = """
        (SELECT EXISTS (SELECT 1 FROM message_hidden WHERE organization_id = $1 AND member_id = $2))
        """;

    private const string NotHiddenByMember = """
        AND NOT EXISTS (SELECT 1 FROM message_hidden mh WHERE mh.organization_id = $1 AND mh.member_id = $2 AND mh.message_id = m.id)
        """;

    // Each of the two counts has two forms, and the CASE runs one. A member who hid nothing pays no probe per message. For one
    // who did, the hidden rows are left out by an ordinary anti-join, which costs what the messages it passes over cost however
    // many the member hid. NOT IN over the hidden ids would be hashed only while they fit work_mem, and scanned for every message
    // above that.
    internal const string SyncRooms = $"""
        SELECT rm.room_id,
               r.kind,
               coalesce(r.name, '') AS room_name,
               coalesce(r.topic, '') AS room_topic,
               CASE WHEN r.kind = {RoomKindDirect} THEN CASE WHEN r.dm_low = $2 THEN r.dm_high ELSE r.dm_low END ELSE NULL END AS peer_member_id,
               r.last_seq,
               r.member_count,
               rm.role,
               rm.last_read_seq,
               rm.mention_count,
               CASE WHEN {MemberHidSomething} THEN (
                   SELECT count(*)::integer FROM (SELECT 1 {UnreadCandidates} {NotHiddenByMember} LIMIT 100) unread_sub
               ) ELSE (
                   SELECT count(*)::integer FROM (SELECT 1 {UnreadCandidates} LIMIT 100) unread_all_sub
               ) END AS unread_capped,
               CASE WHEN {MemberHidSomething} THEN (
                   SELECT count(*)::integer FROM (SELECT 1 {AllMentionCandidates} {NotHiddenByMember} LIMIT 100) all_sub
               ) ELSE (
                   SELECT count(*)::integer FROM (SELECT 1 {AllMentionCandidates} LIMIT 100) all_all_sub
               ) END AS all_mentions_capped,
               r.avatar_object_id,
               rm.is_pinned,
               rm.muted_until,
               rm.is_hidden,
               r.member_permissions,
               r.highlight_admin_messages,
               r.allow_new_member_history,
               r.disappearing_seconds,
               pin.id AS pinned_message_id,
               -- Without its file the whole body is read: generated text is recognised by its end.
               coalesce(CASE WHEN pin.removed_file_name IS NULL THEN left(pin.body, 400) ELSE pin.body END, '') AS pinned_message_preview,
               coalesce(r.managed_source, '') AS managed_source,
               rm.notify_level,
               r.sharing_blocked,
               coalesce(latest.seq, 0) AS last_message_seq,
               latest.sender_id AS last_message_sender_id,
               EXISTS (SELECT 1 FROM member sm WHERE sm.organization_id = rm.organization_id AND sm.id = latest.sender_id AND sm.erased_at IS NOT NULL) AS last_message_sender_erased,
               coalesce(latest.preview, '') AS last_message_preview,
               latest.attachment_content_type,
               latest.attachment_file_name,
               coalesce(latest.recalled, false) AS last_message_recalled,
               coalesce(latest.created_at, rm.joined_at) AS last_activity_at,
               latest.expires_at AS last_message_expires_at,
               r.closed_at IS NOT NULL AS is_closed,
               coalesce(latest.file_removed, false) AS last_message_file_removed,
               pin.removed_file_name AS pinned_removed_file_name
        FROM room_member rm
        JOIN room r ON r.organization_id = rm.organization_id AND r.id = rm.room_id
        LEFT JOIN LATERAL (
            SELECT pm.id, pm.body,
                   CASE WHEN pm.attachment_removed_at IS NOT NULL THEN pm.attachment_file_name END AS removed_file_name
            FROM message pm
            WHERE pm.organization_id = rm.organization_id
              AND pm.room_id = rm.room_id
              AND pm.pinned_at IS NOT NULL
              AND pm.recalled_at IS NULL
              AND pm.seq > rm.cleared_before_seq
              AND (pm.expires_at IS NULL OR pm.expires_at > now())
            ORDER BY pm.pinned_at DESC, pm.seq DESC
            LIMIT 1
        ) pin ON true
        LEFT JOIN LATERAL (
            SELECT lm.seq,
                   lm.sender_id,
                   lm.created_at,
                   lm.expires_at,
                   lm.recalled_at IS NOT NULL AS recalled,
                   lm.recalled_at IS NULL AND lm.attachment_removed_at IS NOT NULL AS file_removed,
                   CASE WHEN lm.recalled_at IS NULL THEN CASE WHEN lm.attachment_removed_at IS NULL THEN left(lm.body, 400) ELSE lm.body END END AS preview,
                   CASE WHEN lm.recalled_at IS NULL AND (lm.attachment_object_id IS NOT NULL OR lm.attachment_removed_at IS NOT NULL) THEN lm.attachment_content_type END AS attachment_content_type,
                   CASE WHEN lm.recalled_at IS NULL AND (lm.attachment_object_id IS NOT NULL OR lm.attachment_removed_at IS NOT NULL) THEN lm.attachment_file_name END AS attachment_file_name
            FROM message lm
            WHERE lm.organization_id = rm.organization_id
              AND lm.room_id = rm.room_id
              AND lm.kind = {MessageKindUser}
              AND lm.seq > rm.cleared_before_seq
              AND (lm.expires_at IS NULL OR lm.expires_at > now())
              AND NOT EXISTS (SELECT 1 FROM message_hidden mh WHERE mh.organization_id = lm.organization_id AND mh.member_id = rm.member_id AND mh.message_id = lm.id)
            ORDER BY lm.seq DESC
            LIMIT 1
        ) latest ON true
        WHERE rm.organization_id = $1 AND rm.member_id = $2 AND r.archived_at IS NULL
        ORDER BY rm.is_pinned DESC, coalesce(latest.created_at, rm.joined_at) DESC, rm.room_id ASC;
        """;

    // One row per changed message, in the order of MessageDeltaColumns, then the member's cleared position and the ids
    // the member hid from $6 up (bounded by $7). Without a changed message there is one row of nulls before those two
    // columns, so both reach the client with the same round trip. A non-member gets no row at all.
    internal const string SyncRoomDelta = $"""
        WITH me AS (
            SELECT cleared_before_seq
            FROM room_member
            WHERE organization_id = $1 AND room_id = $2 AND member_id = $5::uuid
        ),
        gone AS (
            SELECT ARRAY(
                SELECT mh.message_id
                FROM message_hidden mh
                WHERE mh.organization_id = $1 AND mh.member_id = $5::uuid AND mh.room_id = $2
                  AND $6::bigint > 0
                  -- A scalar subquery, not a join: one index probe for each hidden row, never a scan of the room.
                  AND (
                      SELECT m.seq FROM message m
                      WHERE m.organization_id = mh.organization_id AND m.room_id = mh.room_id AND m.id = mh.message_id
                  ) >= GREATEST($6::bigint, me.cleared_before_seq + 1)
                LIMIT $7::bigint
            ) AS hidden_ids, me.cleared_before_seq AS cleared_up_to
            FROM me
        )
        SELECT delta.*, gone.cleared_up_to, gone.hidden_ids
        FROM gone
        LEFT JOIN LATERAL (
            SELECT {MessageDeltaColumns}
            FROM message
            WHERE organization_id = $1 AND room_id = $2
              AND mod_seq > GREATEST($3::bigint, gone.cleared_up_to)
              AND seq > gone.cleared_up_to
              AND (expires_at IS NULL OR expires_at > now())
              AND NOT EXISTS (SELECT 1 FROM message_hidden mh WHERE mh.organization_id = message.organization_id AND mh.member_id = $5::uuid AND mh.message_id = message.id)
            ORDER BY mod_seq ASC
            LIMIT $4::bigint
        ) delta ON true
        ORDER BY delta.mod_seq ASC;
        """;

    internal const string GetNewestRoomMessages = $"""
        WITH me AS (
            SELECT cleared_before_seq
            FROM room_member
            WHERE organization_id = $1 AND room_id = $2 AND member_id = $4::uuid
        )
        SELECT {MessageDeltaColumns}
        FROM message
        WHERE organization_id = $1 AND room_id = $2
          AND seq > (SELECT cleared_before_seq FROM me)
          AND (expires_at IS NULL OR expires_at > now())
          AND NOT EXISTS (SELECT 1 FROM message_hidden mh WHERE mh.organization_id = message.organization_id AND mh.member_id = $4::uuid AND mh.message_id = message.id)
        ORDER BY seq DESC
        LIMIT $3::bigint;
        """;

    internal const string GetRoomHistoryBefore = $"""
        WITH me AS (
            SELECT cleared_before_seq
            FROM room_member
            WHERE organization_id = $1 AND room_id = $2 AND member_id = $5::uuid
        )
        SELECT {MessageDeltaColumns}
        FROM message
        WHERE organization_id = $1 AND room_id = $2
          AND seq < $3::bigint
          AND seq > (SELECT cleared_before_seq FROM me)
          AND (expires_at IS NULL OR expires_at > now())
          AND NOT EXISTS (SELECT 1 FROM message_hidden mh WHERE mh.organization_id = message.organization_id AND mh.member_id = $5::uuid AND mh.message_id = message.id)
        ORDER BY seq DESC
        LIMIT $4::bigint;
        """;

    // GetRoomHistoryBefore with the bound taken from the message $3 (its sequence plus $6), which the member must be
    // able to read; the bound follows the message columns. Without such a message the bound is null and no row matches.
    internal const string GetRoomHistoryAround = $"""
        WITH me AS (
            SELECT cleared_before_seq
            FROM room_member
            WHERE organization_id = $1 AND room_id = $2 AND member_id = $5::uuid
        ),
        target AS (
            SELECT seq + $6::bigint AS bound
            FROM message
            WHERE organization_id = $1 AND room_id = $2 AND id = $3::uuid
              AND seq > (SELECT cleared_before_seq FROM me)
              AND (expires_at IS NULL OR expires_at > now())
              AND NOT EXISTS (SELECT 1 FROM message_hidden mh WHERE mh.organization_id = message.organization_id AND mh.member_id = $5::uuid AND mh.message_id = message.id)
        )
        SELECT {MessageDeltaColumns}, (SELECT bound FROM target) AS bound
        FROM message
        WHERE organization_id = $1 AND room_id = $2
          AND seq < (SELECT bound FROM target)
          AND seq > (SELECT cleared_before_seq FROM me)
          AND (expires_at IS NULL OR expires_at > now())
          AND NOT EXISTS (SELECT 1 FROM message_hidden mh WHERE mh.organization_id = message.organization_id AND mh.member_id = $5::uuid AND mh.message_id = message.id)
        ORDER BY seq DESC
        LIMIT $4::bigint;
        """;
}
