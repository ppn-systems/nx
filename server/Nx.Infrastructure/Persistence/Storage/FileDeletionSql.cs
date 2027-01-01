// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Infrastructure.Persistence.Chat;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Storage;

/// <summary>The deletion of files of messages, of chat rooms and of customer conversations.</summary>
internal static class FileDeletionSql
{
    // A message m of the room r that can still be seen and still shows its file; each statement adds its own expiry test.
    private const string Seen = """
        m.recalled_at IS NULL AND m.attachment_removed_at IS NULL AND m.seq > r.cleared_for_all_seq
        """;

    // $1 organization, $2 object.
    internal const string GetFile = """
        SELECT o.status, o.purpose, o.room_id,
               EXISTS (SELECT 1 FROM omni_message AS c WHERE c.organization_id = $1 AND c.attachment_object_id = o.id),
               EXISTS (SELECT 1 FROM message AS a WHERE a.organization_id = $1 AND a.attachment_object_id = o.id)
        FROM storage_object AS o
        WHERE o.organization_id = $1 AND o.id = $2;
        """;

    // $1 organization, $2 object.
    internal const string IsHeldByQuickReply = """
        SELECT EXISTS (SELECT 1 FROM omni_quick_reply AS q
                       WHERE q.organization_id = $1 AND q.attachment_object_ids @> ARRAY[$2::uuid]);
        """;

    // The customer messages that still show the file, recalled ones too. $1 organization, $2 object.
    internal const string ListCustomerHolders = """
        SELECT m.id, m.conversation_id, m.sender_member_id, u.erased_at IS NOT NULL, m.recalled_at IS NULL, m.delivery_state
        FROM omni_message AS m
        LEFT JOIN member AS u ON u.organization_id = $1 AND u.id = m.sender_member_id
        WHERE m.organization_id = $1 AND m.attachment_object_id = $2 AND m.attachment_removed_at IS NULL
        ORDER BY m.conversation_id, m.seq;
        """;

    // The same rows, locked. Not FOR UPDATE: a send that quotes the picture takes a key share of its row. $1 organization,
    // $2 object.
    internal const string LockCustomerHolders = """
        SELECT m.id, m.conversation_id, m.sender_member_id, m.recalled_at IS NULL, m.delivery_state
        FROM omni_message AS m
        WHERE m.organization_id = $1 AND m.attachment_object_id = $2 AND m.attachment_removed_at IS NULL
        ORDER BY m.conversation_id, m.seq
        FOR NO KEY UPDATE OF m;
        """;

    // Also a message stored since the lock, which the caller then refuses. $1 organization, $2 object, $3 now, $4 member.
    internal const string RemoveCustomerMessageFiles = """
        UPDATE omni_message
        SET attachment_removed_at = $3,
            attachment_removed_by = $4
        WHERE organization_id = $1 AND attachment_object_id = $2 AND attachment_removed_at IS NULL
        RETURNING id;
        """;

    // A file of a customer conversation, uploaded by an agent or received; never one a room message holds. $3 now.
    internal const string RetireCustomerObject = $"""
        UPDATE storage_object AS o
        SET status = {StorageObjectStatusRecalled},
            purge_requested_at = $3::timestamptz
        WHERE o.organization_id = $1 AND o.id = $2
          AND o.purpose IN ({StorageObjectPurposeChatAttachment}, {StorageObjectPurposeOmniMedia})
          AND o.status = {StorageObjectStatusCommitted}
          AND NOT EXISTS (SELECT 1 FROM message AS a WHERE a.organization_id = $1 AND a.attachment_object_id = o.id)
        RETURNING o.object_key, o.size_bytes;
        """;

    // $1 organization, $2 object, $3 now, $4 room.
    internal const string ListHolders = $"""
        SELECT m.id, m.sender_id, u.erased_at IS NOT NULL
        FROM message AS m
        JOIN room AS r ON r.organization_id = $1 AND r.id = m.room_id
        LEFT JOIN member AS u ON u.organization_id = $1 AND u.id = m.sender_id
        WHERE m.organization_id = $1 AND m.attachment_object_id = $2 AND m.room_id = $4
          AND {Seen} AND (m.expires_at IS NULL OR m.expires_at > $3)
        ORDER BY m.seq;
        """;

    // Locks the organization against a hold being set until the deletion commits. $1 organization.
    internal const string LockOrganizationHold = """
        SELECT legal_hold FROM organization WHERE id = $1 FOR SHARE;
        """;

    // Takes the next number of the room and its lock. $1 organization, $2 room.
    internal const string AllocateSeqAndReadHold = """
        UPDATE room SET last_seq = last_seq + 1
        WHERE organization_id = $1 AND id = $2
        RETURNING last_seq, legal_hold;
        """;

    // $1 organization, $2 object, $3 now, $4 room.
    internal const string LockHolders = $"""
        SELECT m.id, m.sender_id
        FROM message AS m
        JOIN room AS r ON r.organization_id = $1 AND r.id = m.room_id
        WHERE m.organization_id = $1 AND m.attachment_object_id = $2 AND m.room_id = $4
          AND {Seen} AND (m.expires_at IS NULL OR m.expires_at > $3)
        ORDER BY m.seq
        FOR UPDATE OF m;
        """;

    // The message keeps its text, reactions and edit time, and its object id until the purge queues the object.
    internal const string RemoveMessageFile = $"""
        UPDATE message
        SET attachment_removed_at = $4,
            attachment_removed_by = $5,
            mod_seq = $6
        WHERE organization_id = $1 AND room_id = $2 AND id = $3
        RETURNING {ChatSqlColumns.MessageColumns};
        """;

    // Like a recall: no later download, and the purge queues the object once the grace has passed. $3 now.
    internal const string RetireObject = $"""
        UPDATE storage_object
        SET status = {StorageObjectStatusRecalled},
            purge_requested_at = $3::timestamptz
        WHERE organization_id = $1 AND id = $2
          AND purpose = {StorageObjectPurposeChatAttachment} AND status = {StorageObjectStatusCommitted}
        RETURNING object_key, size_bytes;
        """;

    // $1 organization, $2 keys, $3 files already tried, $4 now, $5 rows.
    internal const string ListCopies = $"""
        SELECT o.id
        FROM storage_object AS o
        WHERE o.organization_id = $1 AND o.object_key = ANY($2::text[]) AND o.status = {StorageObjectStatusCommitted}
          AND o.purpose = {StorageObjectPurposeChatAttachment} AND o.room_id IS NOT NULL AND o.id <> ALL($3::uuid[])
          AND EXISTS (
              SELECT 1
              FROM message AS m
              JOIN room AS r ON r.organization_id = $1 AND r.id = m.room_id
              WHERE m.organization_id = $1 AND m.attachment_object_id = o.id
                AND {Seen} AND (m.expires_at IS NULL OR m.expires_at > $4))
        ORDER BY o.id
        LIMIT $5;
        """;

    // A key is kept while a committed row holds it. $1 organization, $2 keys.
    internal const string SumFreed = $"""
        SELECT COALESCE(sum(k.size) FILTER (WHERE NOT k.kept), 0)::bigint, COALESCE(bool_or(k.kept), false)
        FROM (
            SELECT max(size_bytes) AS size, bool_or(status = {StorageObjectStatusCommitted}) AS kept
            FROM storage_object
            WHERE organization_id = $1 AND object_key = ANY($2::text[])
            GROUP BY object_key) AS k;
        """;
}
