// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat;

internal static partial class ChatSql
{
    private const string RoomColumns = """
        organization_id, id, kind, name, topic, dm_low, dm_high, last_seq, meta_ver, member_count, post_policy, managed_source, created_by, created_at, archived_at,
               avatar_object_id, member_permissions, highlight_admin_messages, allow_new_member_history, disappearing_seconds, sharing_blocked
        """;

    private const string RoomMemberColumns = """
        organization_id, room_id, member_id, role, joined_at, joined_seq, last_read_seq, mention_count, notify_level, muted_until,
               is_pinned, pinned_at, is_hidden, cleared_before_seq
        """;

    private const string MessageColumns = """
        organization_id, id, room_id, seq, mod_seq, sender_id, client_msg_id, kind, reply_to_message_id, body, mention_all, created_at, edited_at, recalled_at,
               pinned_at, expires_at, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes, attachment_width, attachment_height
        """;

    private const string MessageDeltaColumns = """
        organization_id, id, room_id, seq, mod_seq, sender_id, client_msg_id, kind, reply_to_message_id,
               CASE WHEN recalled_at IS NOT NULL THEN NULL ELSE body END AS body,
               mention_all, created_at, edited_at, recalled_at,
               pinned_at, expires_at, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes, attachment_width, attachment_height,
               EXISTS (SELECT 1 FROM member sm WHERE sm.organization_id = message.organization_id AND sm.id = message.sender_id AND sm.erased_at IS NOT NULL) AS sender_erased
        """;

    internal const string GetRoom = $"""
        SELECT {RoomColumns}
        FROM room
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string GetRoomMember = $"""
        SELECT {RoomMemberColumns}
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3;
        """;

    internal const string GetRoomWithMembership = $"""
        SELECT r.*, m.*
        FROM (SELECT {RoomColumns} FROM room WHERE organization_id = $1 AND id = $2) r
        LEFT JOIN (SELECT {RoomMemberColumns} FROM room_member WHERE organization_id = $1 AND room_id = $2 AND member_id = $3) m ON true;
        """;

    // Caller, room, membership and the receipts setting in one statement: no row means the caller does not exist.
    internal const string GetRoomActor = $"""
        SELECT a.status, a.display_name, o.chat_receipts_enabled, r.*, m.*
        FROM (SELECT status, display_name FROM member WHERE organization_id = $1 AND id = $3) a
        LEFT JOIN (SELECT chat_receipts_enabled FROM organization WHERE id = $1) o ON true
        LEFT JOIN (SELECT {RoomColumns} FROM room WHERE organization_id = $1 AND id = $2) r ON true
        LEFT JOIN (SELECT {RoomMemberColumns} FROM room_member WHERE organization_id = $1 AND room_id = $2 AND member_id = $3) m ON true;
        """;

    internal const string ListRoomMembers = $"""
        SELECT {RoomMemberColumns}
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2;
        """;

    internal const string ListActiveMemberRoomIds = $"""
        SELECT rm.room_id
        FROM room_member rm
        INNER JOIN member m
            ON m.organization_id = rm.organization_id AND m.id = rm.member_id AND m.status = {MemberStatusActive}
        WHERE rm.organization_id = $1 AND rm.member_id = $2;
        """;

    internal const string ListMemberRoomIds = """
        SELECT room_id
        FROM room_member
        WHERE organization_id = $1 AND member_id = $2;
        """;

    internal const string TryInsertDirectRoom = $"""
        INSERT INTO room (organization_id, id, kind, dm_low, dm_high, last_seq, meta_ver, member_count, post_policy, legal_hold, created_by, created_at)
        VALUES ($1, $2, {RoomKindDirect}, $3, $4, 0, 1, 2, {RoomPostPolicyAllMembers}, false, $5, $6)
        ON CONFLICT (organization_id, dm_low, dm_high) WHERE kind = {RoomKindDirect} DO NOTHING
        RETURNING {RoomColumns};
        """;

    internal const string GetDirectRoomByPair = $"""
        SELECT {RoomColumns}
        FROM room
        WHERE organization_id = $1 AND kind = {RoomKindDirect} AND dm_low = $2 AND dm_high = $3;
        """;

    internal const string InsertChannel = $"""
        INSERT INTO room (organization_id, id, kind, name, topic, last_seq, meta_ver, member_count, post_policy, managed_source, legal_hold, created_by, created_at)
        VALUES ($1, $2, $3, $4, $5, 0, $6, $7, $8, $9, false, $10, $11)
        RETURNING {RoomColumns};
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

    internal const string FindMessageByIdempotency = $"""
        SELECT {MessageColumns}
        FROM message
        WHERE organization_id = $1 AND sender_id = $2 AND client_msg_id = $3;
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

    internal const string ListMessageMentionsForSeqs = """
        SELECT seq, member_id
        FROM message_mention
        WHERE organization_id = $1 AND room_id = $2 AND seq = ANY($3)
        ORDER BY seq, member_id;
        """;

    // One round trip for the mentions of many (room, seq) pairs (all-chats search).
    internal const string ListMessageMentionsForRoomSeqs = """
        SELECT mm.room_id, mm.seq, mm.member_id
        FROM message_mention mm
        INNER JOIN unnest($2::uuid[], $3::bigint[]) AS k(room_id, seq)
            ON k.room_id = mm.room_id AND k.seq = mm.seq
        WHERE mm.organization_id = $1
        ORDER BY mm.room_id, mm.seq, mm.member_id;
        """;

    internal const string MarkRoomRead = """
        UPDATE room_member rm
        SET last_read_seq = GREATEST(rm.last_read_seq, LEAST($4, r.last_seq)),
            mention_count = (
                SELECT count(*)::integer
                FROM message_mention mm
                JOIN message m
                  ON m.organization_id = mm.organization_id
                 AND m.room_id = mm.room_id
                 AND m.seq = mm.seq
                WHERE mm.organization_id = rm.organization_id
                  AND mm.room_id = rm.room_id
                  AND mm.member_id = rm.member_id
                  AND mm.seq > GREATEST(rm.last_read_seq, LEAST($4, r.last_seq), rm.cleared_before_seq)
                  AND m.recalled_at IS NULL
                  AND (m.expires_at IS NULL OR m.expires_at > now())
            )
        FROM room r
        WHERE rm.organization_id = $1
          AND rm.room_id = $2
          AND rm.member_id = $3
          AND r.organization_id = rm.organization_id
          AND r.id = rm.room_id
        RETURNING rm.last_read_seq, rm.mention_count;
        """;

    internal const string SyncRooms = $"""
        SELECT rm.room_id,
               r.kind,
               coalesce(r.name, '') AS room_name,
               coalesce(r.topic, '') AS room_topic,
               CASE WHEN r.kind = {RoomKindDirect} THEN CASE WHEN r.dm_low = $2 THEN r.dm_high ELSE r.dm_low END ELSE NULL END AS peer_member_id,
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
                         AND m.seq > GREATEST(rm.last_read_seq, rm.cleared_before_seq)
                         AND m.kind = {MessageKindUser}
                         AND m.recalled_at IS NULL
                         AND (m.expires_at IS NULL OR m.expires_at > now())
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
                         AND m.seq > GREATEST(rm.last_read_seq, rm.cleared_before_seq)
                         AND m.mention_all
                         AND m.recalled_at IS NULL
                         AND (m.expires_at IS NULL OR m.expires_at > now())
                         AND m.sender_id <> rm.member_id
                       LIMIT 100
                   ) all_sub
               ) AS all_mentions_capped,
               r.avatar_object_id,
               rm.is_pinned,
               rm.muted_until,
               rm.is_hidden,
               r.member_permissions,
               r.highlight_admin_messages,
               r.allow_new_member_history,
               r.disappearing_seconds,
               pin.id AS pinned_message_id,
               coalesce(pin.body, '') AS pinned_message_preview,
               coalesce(r.managed_source, '') AS managed_source,
               rm.notify_level,
               r.sharing_blocked
        FROM room_member rm
        JOIN room r ON r.organization_id = rm.organization_id AND r.id = rm.room_id
        LEFT JOIN LATERAL (
            SELECT pm.id, pm.body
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
        WHERE rm.organization_id = $1 AND rm.member_id = $2 AND r.archived_at IS NULL
        ORDER BY rm.is_pinned DESC, r.last_seq DESC, rm.room_id ASC;
        """;

    internal const string SyncRoomDelta = $"""
        WITH me AS (
            SELECT cleared_before_seq
            FROM room_member
            WHERE organization_id = $1 AND room_id = $2 AND member_id = $5::uuid
        )
        SELECT {MessageDeltaColumns}
        FROM message
        WHERE organization_id = $1 AND room_id = $2
          AND mod_seq > GREATEST($3::bigint, (SELECT cleared_before_seq FROM me))
          AND seq > (SELECT cleared_before_seq FROM me)
          AND (expires_at IS NULL OR expires_at > now())
          AND NOT EXISTS (SELECT 1 FROM message_hidden mh WHERE mh.organization_id = message.organization_id AND mh.member_id = $5::uuid AND mh.message_id = message.id)
        ORDER BY mod_seq ASC
        LIMIT $4::bigint;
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

    internal const string ListMemberConversationLabels = """
        SELECT organization_id, member_id, id, name, color_index, sort_order, updated_at
        FROM conversation_label
        WHERE organization_id = $1 AND member_id = $2
        ORDER BY sort_order ASC, name ASC, id ASC;
        """;

    internal const string ListMemberLabelRooms = """
        SELECT label_id, room_id
        FROM conversation_room_label
        WHERE organization_id = $1 AND member_id = $2
        ORDER BY assigned_at ASC, room_id ASC;
        """;

    internal const string CountMemberConversationLabels = """
        SELECT count(*)::integer
        FROM conversation_label
        WHERE organization_id = $1 AND member_id = $2;
        """;

    internal const string InsertConversationLabel = """
        INSERT INTO conversation_label (organization_id, member_id, id, name, color_index, sort_order, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7);
        """;

    internal const string UpdateConversationLabel = """
        UPDATE conversation_label
        SET name = $4, color_index = $5, sort_order = $6, updated_at = $7
        WHERE organization_id = $1 AND member_id = $2 AND id = $3;
        """;

    internal const string DeleteConversationLabelRooms = """
        DELETE FROM conversation_room_label
        WHERE organization_id = $1 AND member_id = $2 AND label_id = $3;
        """;

    internal const string InsertConversationLabelRooms = """
        INSERT INTO conversation_room_label (organization_id, member_id, label_id, room_id, assigned_at)
        SELECT $1, $2, $3, rm.room_id, $5
        FROM room_member rm
        WHERE rm.organization_id = $1
          AND rm.member_id = $2
          AND rm.room_id = ANY($4)
        ON CONFLICT (organization_id, member_id, label_id, room_id) DO NOTHING;
        """;

    internal const string DeleteConversationLabel = """
        DELETE FROM conversation_label
        WHERE organization_id = $1 AND member_id = $2 AND id = $3;
        """;

    internal const string DeleteRoomConversationLabels = """
        DELETE FROM conversation_room_label
        WHERE organization_id = $1 AND member_id = $2 AND room_id = $3;
        """;

    internal const string InsertRoomConversationLabels = """
        INSERT INTO conversation_room_label (organization_id, member_id, label_id, room_id, assigned_at)
        SELECT $1, $2, cl.id, $3, $5
        FROM conversation_label cl
        WHERE cl.organization_id = $1
          AND cl.member_id = $2
          AND cl.id = ANY($4)
        ON CONFLICT (organization_id, member_id, label_id, room_id) DO NOTHING;
        """;

    internal const string ListRoomMemberSummaries = """
        SELECT rm.member_id, m.display_name, rm.role, m.avatar_object_id, rm.joined_at
        FROM room_member rm
        INNER JOIN member m
            ON m.organization_id = rm.organization_id AND m.id = rm.member_id
        WHERE rm.organization_id = $1 AND rm.room_id = $2
        ORDER BY rm.role DESC, m.display_name ASC;
        """;

    internal const string UpdateRoomMemberRole = """
        UPDATE room_member
        SET role = $4
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3
        RETURNING member_id;
        """;

    internal const string UpdateRoomProfile = $"""
        UPDATE room
        SET name = $3,
            topic = $4,
            avatar_object_id = $5,
            meta_ver = meta_ver + 1
        WHERE organization_id = $1 AND id = $2 AND archived_at IS NULL
        RETURNING {RoomColumns};
        """;

    internal const string UpdateRoomManagement = $"""
        UPDATE room
        SET member_permissions = $3,
            highlight_admin_messages = $4,
            allow_new_member_history = $5,
            disappearing_seconds = $6,
            post_policy = $7,
            meta_ver = meta_ver + 1
        WHERE organization_id = $1 AND id = $2 AND archived_at IS NULL
        RETURNING {RoomColumns};
        """;

    internal const string SetRoomSharingBlocked = $"""
        UPDATE room
        SET sharing_blocked = $3,
            meta_ver = meta_ver + 1
        WHERE organization_id = $1 AND id = $2 AND archived_at IS NULL
        RETURNING {RoomColumns};
        """;

    internal const string ArchiveRoom = """
        UPDATE room
        SET archived_at = $3, meta_ver = meta_ver + 1
        WHERE organization_id = $1 AND id = $2 AND archived_at IS NULL
        RETURNING id;
        """;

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

    internal const string ClearRoomHistory = """
        UPDATE room_member
        SET cleared_before_seq = GREATEST(cleared_before_seq, $4)
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3
        RETURNING member_id;
        """;

    internal const string ClearRoomHistoryForMembers = """
        UPDATE room_member
        SET cleared_before_seq = GREATEST(cleared_before_seq, $4::bigint)
        WHERE organization_id = $1::uuid AND room_id = $2::uuid AND member_id = ANY($3::uuid[]);
        """;

    internal const string HideMessageForMember = """
        WITH target AS (
            SELECT m.organization_id, m.room_id, m.id
            FROM message m
            INNER JOIN room_member rm
                ON rm.organization_id = m.organization_id AND rm.room_id = m.room_id AND rm.member_id = $3::uuid
            WHERE m.organization_id = $1::uuid AND m.room_id = $2::uuid AND m.id = $4::uuid
        ),
        ins AS (
            INSERT INTO message_hidden (organization_id, room_id, message_id, member_id, hidden_at)
            SELECT organization_id, room_id, id, $3::uuid, $5::timestamptz FROM target
            ON CONFLICT DO NOTHING
        )
        SELECT 1 FROM target LIMIT 1;
        """;

    internal const string SetMessagePinned = $"""
        UPDATE message
        SET pinned_at = $4,
            pinned_by = $5,
            mod_seq = $6
        WHERE organization_id = $1 AND room_id = $2 AND id = $3 AND recalled_at IS NULL
          AND (expires_at IS NULL OR expires_at > now())
        RETURNING {MessageColumns};
        """;

    // Prefix-aware search. The caller query is always a bound parameter: it is split on whitespace, every non-alphanumeric
    // character is dropped from each token, empty tokens are discarded and each remaining token gets ":*" before the
    // tokens are AND-ed into to_tsquery('nx_vi', ...). A query without a usable token yields a NULL tsquery and so no rows.
    // Keyset paging is newest first on (created_at truncated to milliseconds, id); the wire cursor is millisecond precision.
    internal const string SearchRoomMessages = $"""
        SELECT m.organization_id, m.id, m.room_id, m.seq, m.mod_seq, m.sender_id, m.client_msg_id, m.kind, m.reply_to_message_id, m.body, m.mention_all, m.created_at, m.edited_at, m.recalled_at,
               m.pinned_at, m.expires_at, m.attachment_object_id, m.attachment_file_name, m.attachment_content_type, m.attachment_size_bytes, m.attachment_width, m.attachment_height,
               EXISTS (SELECT 1 FROM member sm WHERE sm.organization_id = m.organization_id AND sm.id = m.sender_id AND sm.erased_at IS NOT NULL) AS sender_erased
        FROM message m
        INNER JOIN room_member rm
            ON rm.organization_id = m.organization_id AND rm.room_id = m.room_id AND rm.member_id = $3
        WHERE m.organization_id = $1
          AND m.room_id = $2
          AND m.recalled_at IS NULL
          AND m.kind = {MessageKindUser}
          AND m.seq > rm.cleared_before_seq
          AND (m.expires_at IS NULL OR m.expires_at > now())
          AND NOT EXISTS (SELECT 1 FROM message_hidden mh WHERE mh.organization_id = m.organization_id AND mh.member_id = $3 AND mh.message_id = m.id)
          AND ($4 = ''
               OR m.search_tsv @@ (SELECT to_tsquery('nx_vi', string_agg(t.tok || ':*', ' & '))
                                   FROM (SELECT regexp_replace(raw.part, '[^0-9A-Za-z\u0300-\u036F\u00C0-\u024F\u1E00-\u1EFF]', '', 'g') AS tok
                                         FROM regexp_split_to_table($4, '\s+') AS raw(part)) t
                                   WHERE t.tok <> '')
               OR lower(nx_unaccent(coalesce(m.attachment_file_name, ''))) LIKE '%' || replace(replace(replace(lower(nx_unaccent($4)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\')
          AND ($5::uuid IS NULL OR m.sender_id = $5)
          AND ($6::timestamptz IS NULL OR m.created_at >= $6)
          AND ($7::timestamptz IS NULL OR m.created_at <= $7)
          AND ($9::timestamptz IS NULL OR (date_trunc('milliseconds', m.created_at), m.id) < ($9::timestamptz, $10::uuid))
        ORDER BY date_trunc('milliseconds', m.created_at) DESC, m.id DESC
        LIMIT $8;
        """;

    // All-rooms scope: no room_id filter, membership comes from the room_member join on the caller ($2). Body FTS only;
    // the unindexed file-name LIKE stays room-scoped so a cross-room scan cannot degrade. An empty query matches nothing.
    internal const string SearchMessagesAllRooms = $"""
        SELECT m.organization_id, m.id, m.room_id, m.seq, m.mod_seq, m.sender_id, m.client_msg_id, m.kind, m.reply_to_message_id, m.body, m.mention_all, m.created_at, m.edited_at, m.recalled_at,
               m.pinned_at, m.expires_at, m.attachment_object_id, m.attachment_file_name, m.attachment_content_type, m.attachment_size_bytes, m.attachment_width, m.attachment_height,
               EXISTS (SELECT 1 FROM member sm WHERE sm.organization_id = m.organization_id AND sm.id = m.sender_id AND sm.erased_at IS NOT NULL) AS sender_erased
        FROM message m
        INNER JOIN room_member rm
            ON rm.organization_id = m.organization_id AND rm.room_id = m.room_id AND rm.member_id = $2
        WHERE m.organization_id = $1
          AND m.recalled_at IS NULL
          AND m.kind = {MessageKindUser}
          AND m.seq > rm.cleared_before_seq
          AND (m.expires_at IS NULL OR m.expires_at > now())
          AND NOT EXISTS (SELECT 1 FROM message_hidden mh WHERE mh.organization_id = m.organization_id AND mh.member_id = $2 AND mh.message_id = m.id)
          AND $3 <> ''
          AND m.search_tsv @@ (SELECT to_tsquery('nx_vi', string_agg(t.tok || ':*', ' & '))
                               FROM (SELECT regexp_replace(raw.part, '[^0-9A-Za-z\u0300-\u036F\u00C0-\u024F\u1E00-\u1EFF]', '', 'g') AS tok
                                     FROM regexp_split_to_table($3, '\s+') AS raw(part)) t
                               WHERE t.tok <> '')
          AND ($4::uuid IS NULL OR m.sender_id = $4)
          AND ($5::timestamptz IS NULL OR m.created_at >= $5)
          AND ($6::timestamptz IS NULL OR m.created_at <= $6)
          AND ($8::timestamptz IS NULL OR (date_trunc('milliseconds', m.created_at), m.id) < ($8::timestamptz, $9::uuid))
        ORDER BY date_trunc('milliseconds', m.created_at) DESC, m.id DESC
        LIMIT $7;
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

    internal const string ListRoomBoardItems = """
        SELECT b.organization_id, b.id, b.room_id, b.author_id, m.display_name, b.kind, b.title, b.content, b.due_at, b.is_pinned, b.created_at, b.updated_at
        FROM room_board_item b
        INNER JOIN member m
            ON m.organization_id = b.organization_id AND m.id = b.author_id
        WHERE b.organization_id = $1 AND b.room_id = $2
        ORDER BY b.is_pinned DESC, b.updated_at DESC, b.id DESC;
        """;

    internal const string UpsertRoomBoardItem = """
        INSERT INTO room_board_item (organization_id, id, room_id, author_id, kind, title, content, due_at, is_pinned, created_at, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)
        ON CONFLICT (organization_id, id) DO UPDATE SET
            kind = EXCLUDED.kind,
            title = EXCLUDED.title,
            content = EXCLUDED.content,
            due_at = EXCLUDED.due_at,
            is_pinned = EXCLUDED.is_pinned,
            updated_at = EXCLUDED.updated_at
        WHERE room_board_item.room_id = EXCLUDED.room_id
        RETURNING organization_id, id, room_id, author_id, kind, title, content, due_at, is_pinned, created_at, updated_at;
        """;

    internal const string DeleteRoomBoardItem = """
        DELETE FROM room_board_item
        WHERE organization_id = $1 AND room_id = $2 AND id = $3
        RETURNING id;
        """;
}
