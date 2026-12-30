-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Staff records (prompt 712): a record of its own beside member, its repeated rows, the retention term and the check
-- value of NX_STAFF_RECORD_KEY. id_number, tax_code, account_number and salary hold ciphertext only.

CREATE TABLE IF NOT EXISTS staff_record (
    organization_id         uuid        NOT NULL,
    id                      uuid        NOT NULL,
    member_id               uuid        NULL,
    name                    text        NOT NULL,
    gender                  smallint    NOT NULL DEFAULT 0,
    birth_date              date        NULL,
    nationality             text        NOT NULL DEFAULT '',
    residence               text        NOT NULL DEFAULT '',
    phone                   text        NOT NULL DEFAULT '',
    emergency_name          text        NOT NULL DEFAULT '',
    emergency_relation      text        NOT NULL DEFAULT '',
    emergency_phone         text        NOT NULL DEFAULT '',
    paper_kind              smallint    NOT NULL DEFAULT 0,
    id_number               bytea       NULL,
    issue_date              date        NULL,
    issue_place             text        NOT NULL DEFAULT '',
    paper_expiry            date        NULL,
    employee_code           text        NOT NULL DEFAULT '',
    position                text        NOT NULL DEFAULT '',
    department              text        NOT NULL DEFAULT '',
    start_date              date        NULL,
    qualification           text        NOT NULL DEFAULT '',
    skill_grade             text        NOT NULL DEFAULT '',
    manager_record_id       uuid        NULL,
    social_insurance        smallint    NOT NULL DEFAULT 0,
    social_insurance_since  date        NULL,
    tax_code                bytea       NULL,
    bank                    text        NOT NULL DEFAULT '',
    account_number          bytea       NULL,
    leaving_date            date        NULL,
    leaving_reason          text        NOT NULL DEFAULT '',
    removable_as_mistake    boolean     NOT NULL DEFAULT true,
    version                 bigint      NOT NULL DEFAULT 1,
    created_at              timestamptz NOT NULL,
    updated_at              timestamptz NOT NULL,
    name_folded             text        GENERATED ALWAYS AS (lower(nx_unaccent(name))) STORED,
    search_folded           text        GENERATED ALWAYS AS
                                (lower(nx_unaccent(name || chr(10) || employee_code || chr(10) || position || chr(10) || department))) STORED,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id) REFERENCES organization (id),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id),
    FOREIGN KEY (organization_id, manager_record_id) REFERENCES staff_record (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_staff_record_member
    ON staff_record (organization_id, member_id) WHERE member_id IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_staff_record_employee_code
    ON staff_record (organization_id, lower(employee_code)) WHERE employee_code <> '';
CREATE INDEX IF NOT EXISTS ix_staff_record_name ON staff_record (organization_id, name_folded, id);
CREATE INDEX IF NOT EXISTS ix_staff_record_manager
    ON staff_record (organization_id, manager_record_id) WHERE manager_record_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS staff_contract (
    organization_id uuid     NOT NULL,
    record_id       uuid     NOT NULL,
    id              uuid     NOT NULL,
    contract_id     uuid     NULL,
    contract_type   smallint NOT NULL DEFAULT 0,
    number          text     NOT NULL DEFAULT '',
    signing_date    date     NOT NULL,
    expiry          date     NULL,
    PRIMARY KEY (organization_id, record_id, id),
    FOREIGN KEY (organization_id, record_id) REFERENCES staff_record (organization_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, record_id, contract_id)
        REFERENCES staff_contract (organization_id, record_id, id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS staff_pay (
    organization_id uuid  NOT NULL,
    record_id       uuid  NOT NULL,
    id              uuid  NOT NULL,
    effective_date  date  NOT NULL,
    salary          bytea NULL,
    pay_grade       text  NOT NULL DEFAULT '',
    PRIMARY KEY (organization_id, record_id, id),
    FOREIGN KEY (organization_id, record_id) REFERENCES staff_record (organization_id, id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS staff_event (
    organization_id uuid     NOT NULL,
    record_id       uuid     NOT NULL,
    id              uuid     NOT NULL,
    kind            smallint NOT NULL,
    event_date      date     NOT NULL,
    text            text     NOT NULL,
    PRIMARY KEY (organization_id, record_id, id),
    FOREIGN KEY (organization_id, record_id) REFERENCES staff_record (organization_id, id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS staff_year (
    organization_id  uuid     NOT NULL,
    record_id        uuid     NOT NULL,
    id               uuid     NOT NULL,
    year             smallint NOT NULL,
    days_off_tenths  integer  NOT NULL DEFAULT 0,
    overtime_tenths  integer  NOT NULL DEFAULT 0,
    PRIMARY KEY (organization_id, record_id, id),
    UNIQUE (organization_id, record_id, year),
    FOREIGN KEY (organization_id, record_id) REFERENCES staff_record (organization_id, id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS staff_retention (
    organization_id uuid    NOT NULL,
    months          integer NOT NULL CHECK (months > 0),
    PRIMARY KEY (organization_id),
    FOREIGN KEY (organization_id) REFERENCES organization (id)
);

CREATE TABLE IF NOT EXISTS staff_key_check (
    organization_id uuid  NOT NULL,
    check_value     bytea NOT NULL,
    PRIMARY KEY (organization_id),
    FOREIGN KEY (organization_id) REFERENCES organization (id)
);

ALTER TABLE staff_record ENABLE ROW LEVEL SECURITY;
ALTER TABLE staff_record FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_staff_record_organization_isolation ON staff_record;
CREATE POLICY nx_staff_record_organization_isolation ON staff_record
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON staff_record TO nx_app;

ALTER TABLE staff_contract ENABLE ROW LEVEL SECURITY;
ALTER TABLE staff_contract FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_staff_contract_organization_isolation ON staff_contract;
CREATE POLICY nx_staff_contract_organization_isolation ON staff_contract
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON staff_contract TO nx_app;

ALTER TABLE staff_pay ENABLE ROW LEVEL SECURITY;
ALTER TABLE staff_pay FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_staff_pay_organization_isolation ON staff_pay;
CREATE POLICY nx_staff_pay_organization_isolation ON staff_pay
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON staff_pay TO nx_app;

ALTER TABLE staff_event ENABLE ROW LEVEL SECURITY;
ALTER TABLE staff_event FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_staff_event_organization_isolation ON staff_event;
CREATE POLICY nx_staff_event_organization_isolation ON staff_event
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON staff_event TO nx_app;

ALTER TABLE staff_year ENABLE ROW LEVEL SECURITY;
ALTER TABLE staff_year FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_staff_year_organization_isolation ON staff_year;
CREATE POLICY nx_staff_year_organization_isolation ON staff_year
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON staff_year TO nx_app;

ALTER TABLE staff_retention ENABLE ROW LEVEL SECURITY;
ALTER TABLE staff_retention FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_staff_retention_organization_isolation ON staff_retention;
CREATE POLICY nx_staff_retention_organization_isolation ON staff_retention
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON staff_retention TO nx_app;

ALTER TABLE staff_key_check ENABLE ROW LEVEL SECURITY;
ALTER TABLE staff_key_check FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_staff_key_check_organization_isolation ON staff_key_check;
CREATE POLICY nx_staff_key_check_organization_isolation ON staff_key_check
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON staff_key_check TO nx_app;
