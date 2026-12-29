-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Data-subject export of one customer contact (prompt 689): kind 6 has a contact as its subject, as kind 3 has.
ALTER TABLE data_subject_request DROP CONSTRAINT IF EXISTS ck_dsr_subject;
ALTER TABLE data_subject_request ADD CONSTRAINT ck_dsr_subject CHECK (
    (kind IN (1, 2) AND subject_member_id IS NOT NULL AND subject_contact_id IS NULL AND subject_channel_account_id IS NULL)
    OR (kind IN (3, 6) AND subject_contact_id IS NOT NULL AND subject_member_id IS NULL AND subject_channel_account_id IS NULL)
    OR (kind IN (4, 5) AND subject_channel_account_id IS NOT NULL AND subject_member_id IS NULL AND subject_contact_id IS NULL));
