// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>Message search.</summary>
internal static class MessageSearchSql
{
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
          -- A deleted room. A correlated read by key, so that the join above keeps its plan.
          AND (SELECT r.archived_at FROM room r WHERE r.organization_id = rm.organization_id AND r.id = rm.room_id) IS NULL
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
}
