// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat;

internal static partial class ChatSql
{
    internal const string LockMessageForMutation = """
        SELECT seq, sender_id, kind, body, recalled_at, expires_at, created_at, attachment_object_id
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

    // Download authorization only serves Committed objects, so retiring the object denies every later download; the purge itself is a separate sweep.
    internal const string RetireRecalledAttachmentObject = $"""
        UPDATE storage_object
        SET status = {StorageObjectStatusRecalled}
        WHERE organization_id = $1 AND room_id = $2 AND id = $3
          AND purpose = {StorageObjectPurposeChatAttachment} AND status = {StorageObjectStatusCommitted};
        """;

    internal const string DeleteRecalledMessageMentions = """
        DELETE FROM message_mention
        WHERE organization_id = $1 AND room_id = $2 AND seq = $3
        RETURNING member_id;
        """;

    internal const string DecrementMentionCountsForRecall = """
        UPDATE room_member
        SET mention_count = GREATEST(0, mention_count - 1)
        WHERE organization_id = $1 AND room_id = $2 AND member_id = ANY($3::uuid[])
          AND last_read_seq < $4 AND cleared_before_seq < $4;
        """;

    internal const string DeletePendingNotificationsForMessage = $"""
        DELETE FROM notification_outbox
        WHERE organization_id = $1 AND room_id = $2 AND seq = $3 AND state = {PushDeliveryStatePending};
        """;
}
