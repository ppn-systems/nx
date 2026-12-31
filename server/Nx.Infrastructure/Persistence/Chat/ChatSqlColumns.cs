// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Chat;

// Column lists that several chat SQL classes select. They are fragments, not statements, so the class name does not end in Sql.
internal static class ChatSqlColumns
{
    internal const string RoomColumns = """
        organization_id, id, kind, name, topic, dm_low, dm_high, last_seq, meta_ver, member_count, post_policy, managed_source, created_by, created_at, archived_at,
               avatar_object_id, member_permissions, highlight_admin_messages, allow_new_member_history, disappearing_seconds, sharing_blocked, closed_at
        """;

    internal const string RoomMemberColumns = """
        organization_id, room_id, member_id, role, joined_at, joined_seq, last_read_seq, mention_count, notify_level, muted_until,
               is_pinned, pinned_at, is_hidden, cleared_before_seq
        """;

    internal const string MessageColumns = """
        organization_id, id, room_id, seq, mod_seq, sender_id, client_msg_id, kind, reply_to_message_id, body, mention_all, created_at, edited_at, recalled_at,
               pinned_at, expires_at, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes, attachment_width, attachment_height,
               attachment_removed_at IS NOT NULL AS picture_removed
        """;

    internal const string MessageDeltaColumns = """
        organization_id, id, room_id, seq, mod_seq, sender_id, client_msg_id, kind, reply_to_message_id,
               CASE WHEN recalled_at IS NOT NULL THEN NULL ELSE body END AS body,
               mention_all, created_at, edited_at, recalled_at,
               pinned_at, expires_at, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes, attachment_width, attachment_height,
               attachment_removed_at IS NOT NULL AS picture_removed,
               EXISTS (SELECT 1 FROM member sm WHERE sm.organization_id = message.organization_id AND sm.id = message.sender_id AND sm.erased_at IS NOT NULL) AS sender_erased
        """;
}
