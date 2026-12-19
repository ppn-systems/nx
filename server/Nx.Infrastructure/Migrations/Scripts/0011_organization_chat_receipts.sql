-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Chat presence (prompt 170): organization-level switch for typing and read receipts.
ALTER TABLE organization ADD COLUMN IF NOT EXISTS chat_receipts_enabled boolean NOT NULL DEFAULT true;
