// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence;

/// <summary>Storage sums and the organization's limit. Rows that share an object key are one stored file.</summary>
internal static class StorageUsageSql
{
    // A file is stored as soon as one of its rows is not an unfinished upload. The first row carries the stored bytes, the
    // others are the unfinished uploads issued after $2.
    internal const string GetAdmissionSum = $"""
        WITH file AS (
            SELECT max(size_bytes) AS size_bytes,
                   bool_and(status = {StorageObjectStatusPending}) AS pending,
                   max(uploader_id::text)::uuid AS uploader_id,
                   max(created_at) AS created_at
            FROM storage_object
            WHERE organization_id = $1
            GROUP BY object_key
        )
        SELECT NULL::uuid AS uploader_id, COALESCE(sum(size_bytes) FILTER (WHERE NOT pending), 0)::bigint AS bytes,
               NULL::timestamptz AS created_at
        FROM file
        UNION ALL
        SELECT uploader_id, size_bytes, created_at FROM file
        WHERE pending AND uploader_id IS NOT NULL AND created_at > $2;
        """;

    // One pass over the organization's rows. A file is described by its oldest row that is not waiting for deletion, a
    // committed one first. Row kinds: 1 totals (bytes, pending, waiting), 2 purpose, 3 month, 4 member, 5 room that is not
    // a direct message, 6 direct messages. No row carries a name: the answer is shared by every caller.
    internal const string GetUsage = $"""
        WITH file AS (
            SELECT DISTINCT ON (object_key)
                   size_bytes, status, purpose, uploader_id, room_id,
                   date_trunc('month', created_at AT TIME ZONE 'UTC') AS month
            FROM storage_object
            WHERE organization_id = $1
            ORDER BY object_key,
                     (status IN ({StorageObjectStatusRecalled}, {StorageObjectStatusPendingDelete})),
                     (status <> {StorageObjectStatusCommitted}),
                     created_at, id
        ),
        described AS (
            SELECT size_bytes, purpose, month, room_id,
                   CASE WHEN purpose <> {StorageObjectPurposeDataExport} THEN uploader_id END AS member_id,
                   status IN ({StorageObjectStatusRecalled}, {StorageObjectStatusPendingDelete}) AS waiting,
                   status = {StorageObjectStatusPending} AS pending
            FROM file
        ),
        sums AS (
            SELECT GROUPING(purpose, month, member_id, room_id) AS grouped, purpose, month, member_id, room_id,
                   COALESCE(sum(size_bytes), 0)::bigint AS total,
                   COALESCE(sum(size_bytes) FILTER (WHERE NOT waiting), 0)::bigint AS live,
                   COALESCE(sum(size_bytes) FILTER (WHERE pending), 0)::bigint AS pending,
                   COALESCE(sum(size_bytes) FILTER (WHERE waiting), 0)::bigint AS waiting
            FROM described
            GROUP BY GROUPING SETS ((), (purpose), (month), (member_id), (room_id))
        )
        SELECT 1 AS kind, NULL::uuid AS id, 0 AS purpose, NULL::timestamp AS month, total AS bytes, pending, waiting
        FROM sums WHERE grouped = 15
        UNION ALL
        SELECT 2, NULL, purpose, NULL, live, 0, 0 FROM sums WHERE grouped = 7 AND live > 0
        UNION ALL
        SELECT 3, NULL, 0, month, live, 0, 0 FROM sums WHERE grouped = 11 AND live > 0 AND month >= $2
        UNION ALL
        (SELECT 4, member_id, 0, NULL, live, 0, 0 FROM sums
         WHERE grouped = 13 AND live > 0 AND member_id IS NOT NULL
         ORDER BY live DESC, member_id
         LIMIT 20)
        UNION ALL
        SELECT 5, s.room_id, 0, NULL, s.live, 0, 0
        FROM sums AS s
        JOIN room AS r ON r.organization_id = $1 AND r.id = s.room_id
        WHERE s.grouped = 14 AND s.live > 0 AND r.kind <> {RoomKindDirect}
        UNION ALL
        SELECT 6, NULL, 0, NULL, COALESCE(sum(s.live), 0)::bigint, 0, 0
        FROM sums AS s
        JOIN room AS r ON r.organization_id = $1 AND r.id = s.room_id
        WHERE s.grouped = 14 AND r.kind = {RoomKindDirect}
        ORDER BY kind, month, bytes DESC, id, purpose;
        """;

    internal const string GetMemberNames = """
        SELECT id, display_name FROM member WHERE organization_id = $1 AND id = ANY($2);
        """;

    // A room is named only when it is a public channel or the caller ($2) is in it.
    internal const string GetRoomNames = $"""
        SELECT r.id, r.name
        FROM room AS r
        WHERE r.organization_id = $1 AND r.id = ANY($3)
          AND (r.kind = {RoomKindPublicChannel} OR EXISTS (
                   SELECT 1 FROM room_member AS rm
                   WHERE rm.organization_id = $1 AND rm.room_id = r.id AND rm.member_id = $2));
        """;

    internal const string GetLimit = """
        SELECT storage_limit_bytes FROM organization WHERE id = $1;
        """;

    // Locks the row so the old number in the audit entry is the one this statement replaces.
    internal const string LockLimit = """
        SELECT storage_limit_bytes FROM organization WHERE id = $1 FOR NO KEY UPDATE;
        """;

    internal const string SetLimit = """
        UPDATE organization SET storage_limit_bytes = $2 WHERE id = $1;
        """;
}
