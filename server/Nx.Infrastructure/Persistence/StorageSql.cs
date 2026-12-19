// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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

    internal const string GetObjectById = """
        SELECT organization_id, id, uploader_id, room_id, purpose, object_key,
               original_file_name, content_type, size_bytes, image_width, image_height,
               status, created_at, committed_at
        FROM storage_object
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string CommitPendingObject = $"""
        UPDATE storage_object
        SET status = {StorageObjectStatusCommitted}, committed_at = $4
        WHERE organization_id = $1 AND id = $2 AND uploader_id = $3 AND status = {StorageObjectStatusPending}
        RETURNING id;
        """;

    internal const string ListExpiredPendingObjects = $"""
        SELECT id, object_key
        FROM storage_object
        WHERE organization_id = $1::uuid AND status = {StorageObjectStatusPending} AND created_at < $2::timestamptz
        ORDER BY created_at
        LIMIT $3::integer;
        """;

    internal const string DeleteExpiredPendingObject = $"""
        DELETE FROM storage_object
        WHERE organization_id = $1::uuid AND id = $2::uuid AND status = {StorageObjectStatusPending} AND created_at < $3::timestamptz
        RETURNING id;
        """;

    internal const string ListOrganizationIds = """
        SELECT id FROM organization ORDER BY id;
        """;

    internal const string ListObjectsPendingDeletion = $"""
        SELECT s.id, s.object_key, s.purge_attempts
        FROM storage_object s
        WHERE s.organization_id = $1::uuid
          AND s.status = {StorageObjectStatusPendingDelete}
          AND s.purge_next_attempt_at <= $2::timestamptz
          AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = s.organization_id AND o.legal_hold)
        ORDER BY s.purge_requested_at, s.id
        LIMIT $3::integer;
        """;

    internal const string CompleteObjectDeletion = $"""
        DELETE FROM storage_object
        WHERE organization_id = $1::uuid AND id = $2::uuid AND status = {StorageObjectStatusPendingDelete}
        RETURNING id;
        """;

    internal const string RecordObjectDeletionFailure = $"""
        UPDATE storage_object
        SET purge_attempts = purge_attempts + 1, purge_next_attempt_at = $3::timestamptz
        WHERE organization_id = $1::uuid AND id = $2::uuid AND status = {StorageObjectStatusPendingDelete};
        """;
}
