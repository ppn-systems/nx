-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.

-- Undo of a sent friend request (prompt 323): kind 3 undo, status 7 withdrawn. Idempotent, forward-only.
ALTER TABLE omni_channel_friend_request DROP CONSTRAINT IF EXISTS ck_omni_channel_friend_request_kind;
ALTER TABLE omni_channel_friend_request ADD CONSTRAINT ck_omni_channel_friend_request_kind CHECK (kind IN (1, 2, 3));
ALTER TABLE omni_channel_friend_request DROP CONSTRAINT IF EXISTS ck_omni_channel_friend_request_status;
ALTER TABLE omni_channel_friend_request ADD CONSTRAINT ck_omni_channel_friend_request_status CHECK (status BETWEEN 1 AND 7);
