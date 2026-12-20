-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Push device last-success tracking retired (prompt 219): written by the FCM satellite, never read. Drops the unused column. Idempotent.
ALTER TABLE push_device DROP COLUMN IF EXISTS last_success_at;
