-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.

-- The picture library (compliance.picture.read) lists the pictures members sent, newest or biggest first, of one room or one
-- sender or all. Only rows that hold a picture are indexed, with the two conditions written as the statements write them.
CREATE INDEX IF NOT EXISTS ix_message_picture_time
    ON message (organization_id, created_at, id)
    WHERE attachment_object_id IS NOT NULL AND attachment_content_type LIKE 'image/%';

CREATE INDEX IF NOT EXISTS ix_message_picture_size
    ON message (organization_id, attachment_size_bytes, id)
    WHERE attachment_object_id IS NOT NULL AND attachment_content_type LIKE 'image/%';

CREATE INDEX IF NOT EXISTS ix_message_picture_room
    ON message (organization_id, room_id, created_at, id)
    WHERE attachment_object_id IS NOT NULL AND attachment_content_type LIKE 'image/%';

CREATE INDEX IF NOT EXISTS ix_message_picture_sender
    ON message (organization_id, sender_id, created_at, id)
    WHERE attachment_object_id IS NOT NULL AND attachment_content_type LIKE 'image/%';
