-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Per-room "block sharing" deterrence flag (prompt 222). Idempotent.
ALTER TABLE room ADD COLUMN IF NOT EXISTS sharing_blocked boolean NOT NULL DEFAULT false;
