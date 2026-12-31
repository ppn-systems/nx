// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence;

internal static class StorageSql
{
    internal const string InsertPendingObject = """
        INSERT INTO storage_object (
            organization_id, id, uploader_id, room_id, purpose, object_key,
            original_file_name, content_type, size_bytes, image_width, image_height,
            status, created_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13);
        """;

    internal const string CloneCommittedObject = $"""
        INSERT INTO storage_object (
            organization_id, id, uploader_id, room_id, purpose, object_key,
            original_file_name, content_type, size_bytes, image_width, image_height,
            status, created_at, committed_at)
        SELECT $1, $3, $5, $4, purpose, object_key,
               original_file_name, content_type, size_bytes, image_width, image_height,
               {StorageObjectStatusCommitted}, $6, $6
        FROM storage_object
        WHERE organization_id = $1 AND id = $2
          AND purpose = {StorageObjectPurposeChatAttachment}
          AND status = {StorageObjectStatusCommitted}
        ON CONFLICT (organization_id, id) DO NOTHING
        RETURNING id;
        """;

    internal const string GetObjectById = """
        SELECT organization_id, id, uploader_id, room_id, purpose, object_key,
               original_file_name, content_type, size_bytes, image_width, image_height,
               status, created_at, committed_at
        FROM storage_object
        WHERE organization_id = $1 AND id = $2;
        """;

    // The object's columns as GetObjectById lists them, then whether the sender's $4 is stored and whether a message holds the object.
    internal const string GetAttachmentSendFacts = """
        SELECT o.organization_id, o.id, o.uploader_id, o.room_id, o.purpose, o.object_key,
               o.original_file_name, o.content_type, o.size_bytes, o.image_width, o.image_height,
               o.status, o.created_at, o.committed_at,
               EXISTS (SELECT 1 FROM message s
                       WHERE s.organization_id = $1 AND s.sender_id = $3 AND s.client_msg_id = $4),
               EXISTS (SELECT 1 FROM message r
                       WHERE r.organization_id = $1 AND r.attachment_object_id = $2)
        FROM storage_object o
        WHERE o.organization_id = $1 AND o.id = $2;
        """;

    internal const string CommitPendingObject = $"""
        UPDATE storage_object
        SET status = {StorageObjectStatusCommitted}, committed_at = $4
        WHERE organization_id = $1 AND id = $2 AND uploader_id = $3 AND status = {StorageObjectStatusPending}
        RETURNING id;
        """;

    // Taken by the transaction that stores file ids, after its room, conversation or quick reply lock. A row that was queued for
    // deletion, also while this waited for it, is not returned. $2 = object ids.
    internal const string LockCommittedObjects = $"""
        SELECT id
        FROM storage_object
        WHERE organization_id = $1 AND id = ANY($2::uuid[]) AND status = {StorageObjectStatusCommitted}
        ORDER BY id
        FOR SHARE;
        """;

    // The copy made for a forward that is refused because its source is gone: no link is given for it and the purge queues it.
    // $1 organization, $2 copy, $3 now.
    internal const string RetireRefusedForwardCopy = $"""
        UPDATE storage_object AS s
        SET status = {StorageObjectStatusRecalled},
            purge_requested_at = $3::timestamptz
        WHERE s.organization_id = $1 AND s.id = $2 AND s.status = {StorageObjectStatusCommitted}
          AND NOT EXISTS (SELECT 1 FROM message AS m WHERE m.organization_id = $1 AND m.attachment_object_id = s.id);
        """;

    // Waits for a writer that is storing one of the ids, so the statement after it sees what that writer stored.
    internal const string LockObjectsForRemoval = """
        SELECT id
        FROM storage_object
        WHERE organization_id = $1 AND id = ANY($2::uuid[])
        ORDER BY id
        FOR UPDATE;
        """;

    // A message sent from a quick reply, and another quick reply, may hold the same object. $2 = object ids, $3 = now.
    internal const string QueueUnreferencedQuickReplyAttachments = $"""
        UPDATE storage_object s
        SET status = {StorageObjectStatusPendingDelete},
            purge_requested_at = COALESCE(s.purge_requested_at, $3),
            purge_attempts = 0,
            purge_next_attempt_at = COALESCE(s.purge_next_attempt_at, $3)
        WHERE s.organization_id = $1
          AND s.purpose = {StorageObjectPurposeChatAttachment}
          AND s.status IN ({StorageObjectStatusPending}, {StorageObjectStatusCommitted})
          AND s.id = ANY($2::uuid[])
          AND NOT EXISTS (SELECT 1 FROM message x WHERE x.organization_id = $1 AND x.attachment_object_id = s.id)
          AND NOT EXISTS (SELECT 1 FROM omni_message o WHERE o.organization_id = $1 AND o.attachment_object_id = s.id)
          AND NOT EXISTS (SELECT 1 FROM omni_quick_reply q WHERE q.organization_id = $1 AND s.id = ANY(q.attachment_object_ids));
        """;

    internal const string ListExpiredPendingObjects = $"""
        SELECT id, object_key
        FROM storage_object
        WHERE organization_id = $1::uuid AND status = {StorageObjectStatusPending} AND created_at < $2::timestamptz
          AND purpose <> {StorageObjectPurposeStaffRecordFile}
        ORDER BY created_at
        LIMIT $3::integer;
        """;

    internal const string DeleteExpiredPendingObjects = $"""
        DELETE FROM storage_object
        WHERE organization_id = $1::uuid AND id = ANY($2::uuid[]) AND status = {StorageObjectStatusPending} AND created_at < $3::timestamptz
          AND purpose <> {StorageObjectPurposeStaffRecordFile}
        RETURNING id;
        """;

    // $2 cutoff, $3 now, $4 limit. An abandoned staff upload keeps its row until the store confirms the deletion.
    internal const string QueueAbandonedStaffUploads = $"""
        UPDATE storage_object
        SET status = {StorageObjectStatusPendingDelete}, purge_requested_at = $3::timestamptz, purge_attempts = 0,
            purge_next_attempt_at = $3::timestamptz
        WHERE organization_id = $1::uuid AND status = {StorageObjectStatusPending}
          AND id IN (SELECT id FROM storage_object
                     WHERE organization_id = $1::uuid AND status = {StorageObjectStatusPending}
                       AND purpose = {StorageObjectPurposeStaffRecordFile} AND created_at < $2::timestamptz
                     ORDER BY created_at
                     LIMIT $4::integer);
        """;

    // $2 limit. Recognised by the purpose and no commit: no legal hold and no due time holds them back.
    internal const string ListAbandonedStaffDeletions = $"""
        SELECT id, object_key
        FROM storage_object
        WHERE organization_id = $1::uuid AND status = {StorageObjectStatusPendingDelete}
          AND purpose = {StorageObjectPurposeStaffRecordFile} AND committed_at IS NULL
        ORDER BY purge_next_attempt_at, id
        LIMIT $2::integer;
        """;

    internal const string ListOrganizationIds = """
        SELECT id FROM organization ORDER BY id;
        """;

    // A legal hold of the organization or of the file's room keeps the row queued. A queued row of a held room also still
    // needs its blob, so it counts as another use of the key.
    internal const string ListObjectsPendingDeletion = $"""
        SELECT s.id, s.object_key, s.purge_attempts,
               EXISTS (SELECT 1 FROM storage_object o
                       WHERE o.organization_id = s.organization_id
                         AND o.object_key = s.object_key
                         AND o.id <> s.id
                         AND (o.status <> {StorageObjectStatusPendingDelete}
                              OR EXISTS (SELECT 1 FROM room h
                                         WHERE h.organization_id = o.organization_id AND h.id = o.room_id AND h.legal_hold))) AS blob_shared
        FROM storage_object s
        WHERE s.organization_id = $1::uuid
          AND s.status = {StorageObjectStatusPendingDelete}
          AND s.purge_next_attempt_at <= $2::timestamptz
          AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = s.organization_id AND o.legal_hold)
          AND NOT EXISTS (SELECT 1 FROM room r WHERE r.organization_id = s.organization_id AND r.id = s.room_id AND r.legal_hold)
        ORDER BY s.purge_requested_at, s.id
        LIMIT $3::integer;
        """;

    internal const string CompleteObjectDeletions = $"""
        DELETE FROM storage_object
        WHERE organization_id = $1::uuid AND id = ANY($2::uuid[]) AND status = {StorageObjectStatusPendingDelete}
        RETURNING id;
        """;

    internal const string RecordObjectDeletionFailures = $"""
        UPDATE storage_object AS s
        SET purge_attempts = s.purge_attempts + 1, purge_next_attempt_at = r.next_attempt_at
        FROM unnest($2::uuid[], $3::timestamptz[]) AS r(id, next_attempt_at)
        WHERE s.organization_id = $1::uuid AND s.id = r.id AND s.status = {StorageObjectStatusPendingDelete};
        """;
}
