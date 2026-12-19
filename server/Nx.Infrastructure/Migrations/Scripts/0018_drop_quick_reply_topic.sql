-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Quick-reply topics retired (prompt 186): no client ever created or read one. Drops the unused column and table. Idempotent.
ALTER TABLE omni_quick_reply DROP COLUMN IF EXISTS topic_id;
DROP TABLE IF EXISTS omni_quick_reply_topic;
