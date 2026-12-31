// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.Chat.ChatSqlColumns;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat.Messages;

/// <summary>
/// The one predicate for which mentions count in <c>room_member.mention_count</c>, used by mark-read, recall, the retention purge,
/// hide and clear. A statement writes its own <c>SELECT</c> list before it, supplies <c>rm</c> (the member's row) and
/// <c>clock.at</c> (the instant that decides what has ended), and may narrow it with further <c>AND</c> clauses for a position
/// or a hidden message that it is writing itself and so cannot see yet.
/// </summary>
internal static class MentionCountSqlColumns
{
    internal const string CountedMentions = """
        FROM message_mention mm
        JOIN message m
          ON m.organization_id = mm.organization_id
         AND m.room_id = mm.room_id
         AND m.seq = mm.seq
        WHERE mm.organization_id = rm.organization_id
          AND mm.room_id = rm.room_id
          AND mm.member_id = rm.member_id
          AND mm.seq > GREATEST(rm.last_read_seq, rm.cleared_before_seq)
          AND m.recalled_at IS NULL
          AND (m.expires_at IS NULL OR m.expires_at > clock.at)
          AND NOT EXISTS (
              SELECT 1 FROM message_hidden mh
              WHERE mh.organization_id = m.organization_id AND mh.member_id = rm.member_id AND mh.message_id = m.id
          )
        """;
}

/// <summary>Edit and recall, with the cleanup a recall needs.</summary>
internal static class MessageMutationSql
{
    internal const string LockMessageForMutation = """
        SELECT seq, sender_id, kind, body, recalled_at, expires_at, created_at, attachment_object_id,
               EXISTS (SELECT 1 FROM poll p WHERE p.organization_id = message.organization_id AND p.message_id = message.id),
               attachment_removed_at IS NOT NULL
        FROM message
        WHERE organization_id = $1 AND room_id = $2 AND id = $3
        FOR UPDATE;
        """;

    internal const string ApplyMessageEdit = $"""
        UPDATE message
        SET body = $4,
            edited_at = $5,
            mod_seq = $6
        WHERE organization_id = $1 AND room_id = $2 AND id = $3
        RETURNING {MessageColumns};
        """;

    internal const string ApplyMessageRecall = $"""
        UPDATE message
        SET body = NULL,
            recalled_at = $4,
            recalled_by = $5,
            pinned_at = NULL,
            pinned_by = NULL,
            attachment_object_id = NULL,
            attachment_file_name = '',
            attachment_content_type = '',
            attachment_size_bytes = 0,
            attachment_width = 0,
            attachment_height = 0,
            attachment_count = 0,
            mod_seq = $6
        WHERE organization_id = $1 AND room_id = $2 AND id = $3
        RETURNING {MessageColumns};
        """;

    // Download authorization only serves Committed objects, so retiring the object denies every later download. purge_requested_at records the
    // recall time ($4); the retention purge promotes the object to the delete queue once the recalled-attachment grace has passed.
    internal const string RetireRecalledAttachmentObject = $"""
        UPDATE storage_object
        SET status = {StorageObjectStatusRecalled},
            purge_requested_at = $4::timestamptz
        WHERE organization_id = $1 AND room_id = $2 AND id = $3
          AND purpose = {StorageObjectPurposeChatAttachment} AND status = {StorageObjectStatusCommitted};
        """;

    internal const string DeleteRecalledMessageMentions = """
        DELETE FROM message_mention
        WHERE organization_id = $1 AND room_id = $2 AND seq = $3
        RETURNING room_id, member_id;
        """;

    // Locks exactly the (room, member) pairs whose mention rows were deleted, in a stable order. The recompute below is a separate statement
    // so it takes a fresh snapshot after the lock and counts a send that committed in between.
    internal const string LockMentionTargets = """
        SELECT rm.room_id, rm.member_id
        FROM room_member rm
        JOIN unnest($2::uuid[], $3::uuid[]) AS t(room_id, member_id)
          ON rm.room_id = t.room_id AND rm.member_id = t.member_id
        WHERE rm.organization_id = $1
        ORDER BY rm.room_id, rm.member_id
        FOR UPDATE OF rm;
        """;

    // Idempotent: the predicate of MarkRoomRead, applied to exactly the given pairs. $4 is the clock.
    internal const string RecomputeMentionCounts = $"""
        UPDATE room_member rm
        SET mention_count = (
            SELECT count(*)::integer
            {MentionCountSqlColumns.CountedMentions})
        FROM unnest($2::uuid[], $3::uuid[]) AS t(room_id, member_id),
             (SELECT $4::timestamptz AS at) AS clock
        WHERE rm.organization_id = $1 AND rm.room_id = t.room_id AND rm.member_id = t.member_id;
        """;

    internal const string DeletePendingNotificationsForMessage = $"""
        DELETE FROM notification_outbox
        WHERE organization_id = $1 AND room_id = $2 AND seq = $3 AND state = {PushDeliveryStatePending};
        """;

    internal const string DeleteReactionsForRecalledMessage = """
        DELETE FROM message_reaction
        WHERE organization_id = $1 AND room_id = $2 AND message_id = $3;
        """;
}
