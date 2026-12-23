-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Why an outbound message was not sent, as the DeliveryFailureReason number; 0 in every other delivery state.
-- No backfill: a message that failed earlier keeps 0 and reads as the general text.

ALTER TABLE omni_message ADD COLUMN IF NOT EXISTS failure_reason smallint NOT NULL DEFAULT 0;
