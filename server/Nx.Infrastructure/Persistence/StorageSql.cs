// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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

    internal const string CommitPendingObject = """
        UPDATE storage_object
        SET status = 2, committed_at = $4
        WHERE organization_id = $1 AND id = $2 AND uploader_id = $3 AND status = 1
        RETURNING id;
        """;
}
