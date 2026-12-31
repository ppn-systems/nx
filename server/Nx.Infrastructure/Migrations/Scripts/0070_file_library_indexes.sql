-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.

-- The file library (compliance.file.read) lists the committed files of an organization, newest or biggest first, of one room,
-- one uploader or all. Each condition is written as the statements write it.
CREATE INDEX IF NOT EXISTS ix_storage_object_library_time
    ON storage_object (organization_id, created_at, id)
    WHERE status = 2;

CREATE INDEX IF NOT EXISTS ix_storage_object_library_size
    ON storage_object (organization_id, size_bytes, id)
    WHERE status = 2;

CREATE INDEX IF NOT EXISTS ix_storage_object_library_room
    ON storage_object (organization_id, room_id, created_at, id)
    WHERE status = 2;

CREATE INDEX IF NOT EXISTS ix_storage_object_library_uploader
    ON storage_object (organization_id, uploader_id, created_at, id)
    WHERE status = 2;

-- The files few rows are: not pictures, chat or customer files outside a room, and everything that is no sent file.
CREATE INDEX IF NOT EXISTS ix_storage_object_library_not_picture
    ON storage_object (organization_id, created_at, id)
    WHERE status = 2 AND content_type NOT LIKE 'image/%';

CREATE INDEX IF NOT EXISTS ix_storage_object_library_not_picture_size
    ON storage_object (organization_id, size_bytes, id)
    WHERE status = 2 AND content_type NOT LIKE 'image/%';

CREATE INDEX IF NOT EXISTS ix_storage_object_library_outside_room
    ON storage_object (organization_id, created_at, id)
    WHERE status = 2 AND room_id IS NULL AND purpose IN (4, 5);

CREATE INDEX IF NOT EXISTS ix_storage_object_library_not_sent
    ON storage_object (organization_id, created_at, id)
    WHERE status = 2 AND purpose NOT IN (4, 5);
