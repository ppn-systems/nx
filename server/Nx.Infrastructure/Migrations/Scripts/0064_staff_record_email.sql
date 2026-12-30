-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Contact e-mail of a staff record (prompt 724). Not unique: it opens nothing, no sign-in or notification reads it.

ALTER TABLE staff_record ADD COLUMN IF NOT EXISTS email text NOT NULL DEFAULT '';
