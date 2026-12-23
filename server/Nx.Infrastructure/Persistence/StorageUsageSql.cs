// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence;

/// <summary>Storage sums and the organization's limit. Rows that share an object key are one stored file.</summary>
internal static class StorageUsageSql
{
    internal const string GetUsedBytes = """
        SELECT COALESCE(sum(f.size_bytes), 0)::bigint
        FROM (SELECT max(size_bytes) AS size_bytes
              FROM storage_object
              WHERE organization_id = $1
              GROUP BY object_key) AS f;
        """;

    // One pass over the organization's rows. A file is described by its oldest row that is not waiting for deletion, a
    // committed one first. Row kinds: 1 totals (bytes, pending, waiting), 2 purpose, 3 month, 4 member, 5 named room,
    // 6 direct messages, 7 every room that is not a direct message.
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
        ),
        rooms AS (
            SELECT r.id, r.name, r.kind, s.live,
                   r.kind = {RoomKindPublicChannel} OR EXISTS (
                       SELECT 1 FROM room_member AS rm
                       WHERE rm.organization_id = $1 AND rm.room_id = r.id AND rm.member_id = $2) AS known
            FROM sums AS s
            JOIN room AS r ON r.organization_id = $1 AND r.id = s.room_id
            WHERE s.grouped = 14 AND s.live > 0
        )
        SELECT 1 AS kind, NULL::uuid AS id, NULL::text AS name, 0 AS purpose, NULL::timestamp AS month,
               total AS bytes, pending, waiting
        FROM sums WHERE grouped = 15
        UNION ALL
        SELECT 2, NULL, NULL, purpose, NULL, live, 0, 0 FROM sums WHERE grouped = 7 AND live > 0
        UNION ALL
        SELECT 3, NULL, NULL, 0, month, live, 0, 0 FROM sums WHERE grouped = 11 AND live > 0 AND month >= $3
        UNION ALL
        (SELECT 4, m.id, m.display_name, 0, NULL, s.live, 0, 0
         FROM sums AS s
         JOIN member AS m ON m.organization_id = $1 AND m.id = s.member_id
         WHERE s.grouped = 13 AND s.live > 0
         ORDER BY s.live DESC, m.id
         LIMIT 20)
        UNION ALL
        (SELECT 5, id, name, 0, NULL, live, 0, 0 FROM rooms
         WHERE known AND kind <> {RoomKindDirect}
         ORDER BY live DESC, id
         LIMIT 20)
        UNION ALL
        SELECT 6, NULL, NULL, 0, NULL, COALESCE(sum(live), 0)::bigint, 0, 0 FROM rooms WHERE kind = {RoomKindDirect}
        UNION ALL
        SELECT 7, NULL, NULL, 0, NULL, COALESCE(sum(live), 0)::bigint, 0, 0 FROM rooms WHERE kind <> {RoomKindDirect}
        ORDER BY kind, month, bytes DESC, id, purpose;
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
