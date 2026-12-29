-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- The conversations of one contact. The list of customers in care reads them per customer, to decide who sees it and which
-- conversation to open; without this each read scans every conversation of the organization.

CREATE INDEX IF NOT EXISTS ix_omni_conversation_contact
    ON omni_conversation (organization_id, contact_id);
