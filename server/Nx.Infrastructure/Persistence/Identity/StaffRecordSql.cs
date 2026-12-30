// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>Statements of staff records. <c>$1</c> is the organization and, where a record is named, <c>$2</c> it.</summary>
internal static class StaffRecordSql
{
    // The fields of the legal minimum a record lacks, as the bits of StaffMissingFields; the row and the filter both use
    // this one expression, and nothing is decrypted. The statement provides d.today.
    private const string MissingExpression = $"""
        (CASE WHEN r.gender = {MemberGenderUnspecified} THEN 1 ELSE 0 END
         | CASE WHEN r.birth_date IS NULL THEN 2 ELSE 0 END
         | CASE WHEN r.nationality = '' THEN 4 ELSE 0 END
         | CASE WHEN r.residence = '' THEN 8 ELSE 0 END
         | CASE WHEN r.id_number IS NULL THEN 16 ELSE 0 END
         | CASE WHEN r.qualification = '' THEN 32 ELSE 0 END
         | CASE WHEN r.position = '' THEN 64 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_contract c
                                 WHERE c.organization_id = $1 AND c.record_id = r.id AND c.contract_id IS NULL) THEN 128 ELSE 0 END
         | CASE WHEN r.start_date IS NULL THEN 256 ELSE 0 END
         | CASE WHEN r.social_insurance = {StaffSocialInsuranceNotAnswered} THEN 512 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_pay p
                                 WHERE p.organization_id = $1 AND p.record_id = r.id
                                   AND p.salary IS NOT NULL AND p.effective_date <= d.today) THEN 1024 ELSE 0 END)
        """;

    // $2 search ('' = all), $3 working only, $4 today, $5 left only, $6 after name, $7 after id (null = first page),
    // $8 missing only, $9 expiring within days (0 = off), $10 retention over only, $11 rows to read.
    // The contract that counts is the one signed last, annexes aside; on one day the later expiry, none counting as latest.
    internal const string List = $"""
        SELECT id, name, name_folded, employee_code, position, department, start_date, leaving_date, linked, contract_expiry, missing
        FROM (
            SELECT r.id, r.name, r.name_folded, r.employee_code, r.position, r.department, r.start_date, r.leaving_date,
                   r.member_id IS NOT NULL AS linked,
                   (SELECT c.expiry FROM staff_contract c
                    WHERE c.organization_id = $1 AND c.record_id = r.id AND c.contract_id IS NULL
                    ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST, c.id DESC
                    LIMIT 1) AS contract_expiry,
                   {MissingExpression} AS missing
            FROM staff_record r
            CROSS JOIN (SELECT $4::date AS today) d
            WHERE r.organization_id = $1
              AND ($2::text = '' OR r.search_folded LIKE '%' || replace(replace(replace(lower(nx_unaccent($2::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\')
              AND (NOT $3::boolean OR r.leaving_date IS NULL OR r.leaving_date > $4::date)
              AND (NOT $5::boolean OR r.leaving_date <= $4::date)
              AND ($7::uuid IS NULL OR (r.name_folded, r.id) > ($6::text, $7::uuid))
        ) listed
        WHERE (NOT $8::boolean OR missing <> 0)
          AND ($9::int = 0 OR (contract_expiry <= $4::date + $9::int AND (leaving_date IS NULL OR leaving_date > $4::date)))
          AND (NOT $10::boolean OR (leaving_date + make_interval(months => (
                  SELECT months FROM staff_retention WHERE organization_id = $1)))::date < $4::date)
        ORDER BY name_folded, id
        LIMIT $11;
        """;

    // $3 today.
    internal const string SelectMissing = $"""
        SELECT {MissingExpression} AS missing
        FROM staff_record r
        CROSS JOIN (SELECT $3::date AS today) d
        WHERE r.organization_id = $1 AND r.id = $2;
        """;

    // $2 accounts.
    internal const string SelectByAccounts = """
        SELECT member_id, id FROM staff_record WHERE organization_id = $1 AND member_id = ANY($2);
        """;

    internal const string SelectKeyCheck = """
        SELECT check_value FROM staff_key_check WHERE organization_id = $1;
        """;

    internal const string InsertKeyCheck = """
        INSERT INTO staff_key_check (organization_id, check_value) VALUES ($1, $2)
        ON CONFLICT (organization_id) DO NOTHING;
        """;

    internal const string SelectRecord = """
        SELECT r.member_id, r.name, r.gender, r.birth_date, r.nationality, r.residence, r.phone, r.emergency_name, r.emergency_relation, r.emergency_phone, r.paper_kind, r.id_number, r.issue_date, r.issue_place, r.paper_expiry, r.employee_code, r.position, r.department, r.start_date, r.qualification, r.skill_grade, r.manager_record_id, r.social_insurance, r.social_insurance_since, r.tax_code, r.bank, r.account_number, r.leaving_date, r.leaving_reason, r.removable_as_mistake, r.version,
               COALESCE((SELECT m.display_name FROM member m WHERE m.organization_id = $1 AND m.id = r.member_id), ''),
               COALESCE((SELECT x.name FROM staff_record x WHERE x.organization_id = $1 AND x.id = r.manager_record_id), ''),
               (SELECT o.legal_hold FROM organization o WHERE o.id = $1),
               COALESCE((SELECT t.months FROM staff_retention t WHERE t.organization_id = $1), 0),
               (SELECT k.check_value FROM staff_key_check k WHERE k.organization_id = $1)
        FROM staff_record r
        WHERE r.organization_id = $1 AND r.id = $2;
        """;

    internal const string SelectContracts = """
        SELECT id, contract_id, contract_type, number, signing_date, expiry
        FROM staff_contract
        WHERE organization_id = $1 AND record_id = $2
        ORDER BY signing_date, id;
        """;

    internal const string SelectPay = """
        SELECT id, effective_date, salary, pay_grade
        FROM staff_pay
        WHERE organization_id = $1 AND record_id = $2
        ORDER BY effective_date, id;
        """;

    internal const string SelectEvents = """
        SELECT id, kind, event_date, text
        FROM staff_event
        WHERE organization_id = $1 AND record_id = $2
        ORDER BY event_date, id;
        """;

    internal const string SelectYears = """
        SELECT id, year, days_off_tenths, overtime_tenths
        FROM staff_year
        WHERE organization_id = $1 AND record_id = $2
        ORDER BY year;
        """;

    // The link without a lock: it names the member to lock before the record.
    internal const string SelectLink = """
        SELECT member_id FROM staff_record WHERE organization_id = $1 AND id = $2;
        """;

    // $2 member. An erased member counts as gone; the lock makes an erasure and a new link wait for each other.
    internal const string LockMember = """
        SELECT erased_at IS NOT NULL FROM member WHERE organization_id = $1 AND id = $2 FOR SHARE;
        """;

    internal const string LockRecord = """
        SELECT member_id, version FROM staff_record WHERE organization_id = $1 AND id = $2 FOR UPDATE;
        """;

    // $3 name, $4 now.
    internal const string Insert = """
        INSERT INTO staff_record (organization_id, id, name, created_at, updated_at)
        VALUES ($1, $2, $3, $4, $4)
        ON CONFLICT (organization_id, id) DO NOTHING;
        """;

    // $3.. every column, $34 now.
    internal const string Update = """
        UPDATE staff_record
        SET member_id = $3,
            name = $4,
            gender = $5,
            birth_date = $6,
            nationality = $7,
            residence = $8,
            phone = $9,
            emergency_name = $10,
            emergency_relation = $11,
            emergency_phone = $12,
            paper_kind = $13,
            id_number = $14,
            issue_date = $15,
            issue_place = $16,
            paper_expiry = $17,
            employee_code = $18,
            position = $19,
            department = $20,
            start_date = $21,
            qualification = $22,
            skill_grade = $23,
            manager_record_id = $24,
            social_insurance = $25,
            social_insurance_since = $26,
            tax_code = $27,
            bank = $28,
            account_number = $29,
            leaving_date = $30,
            leaving_reason = $31,
            removable_as_mistake = $32,
            version = $33,
            updated_at = $34
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string UpsertContract = """
        INSERT INTO staff_contract (organization_id, record_id, id, contract_id, contract_type, number, signing_date, expiry)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8)
        ON CONFLICT (organization_id, record_id, id) DO UPDATE
        SET contract_type = EXCLUDED.contract_type, number = EXCLUDED.number,
            signing_date = EXCLUDED.signing_date, expiry = EXCLUDED.expiry;
        """;

    internal const string UpsertPay = """
        INSERT INTO staff_pay (organization_id, record_id, id, effective_date, salary, pay_grade)
        VALUES ($1, $2, $3, $4, $5, $6)
        ON CONFLICT (organization_id, record_id, id) DO UPDATE
        SET effective_date = EXCLUDED.effective_date, salary = EXCLUDED.salary, pay_grade = EXCLUDED.pay_grade;
        """;

    internal const string UpsertEvent = """
        INSERT INTO staff_event (organization_id, record_id, id, kind, event_date, text)
        VALUES ($1, $2, $3, $4, $5, $6)
        ON CONFLICT (organization_id, record_id, id) DO UPDATE
        SET kind = EXCLUDED.kind, event_date = EXCLUDED.event_date, text = EXCLUDED.text;
        """;

    internal const string UpsertYear = """
        INSERT INTO staff_year (organization_id, record_id, id, year, days_off_tenths, overtime_tenths)
        VALUES ($1, $2, $3, $4, $5, $6)
        ON CONFLICT (organization_id, record_id, id) DO UPDATE
        SET year = EXCLUDED.year, days_off_tenths = EXCLUDED.days_off_tenths, overtime_tenths = EXCLUDED.overtime_tenths;
        """;

    // $3 row. An annex goes with its contract (foreign key).
    internal const string DeleteContract = """
        DELETE FROM staff_contract WHERE organization_id = $1 AND record_id = $2 AND id = $3;
        """;

    internal const string DeletePay = """
        DELETE FROM staff_pay WHERE organization_id = $1 AND record_id = $2 AND id = $3;
        """;

    internal const string DeleteEvent = """
        DELETE FROM staff_event WHERE organization_id = $1 AND record_id = $2 AND id = $3;
        """;

    internal const string DeleteYear = """
        DELETE FROM staff_year WHERE organization_id = $1 AND record_id = $2 AND id = $3;
        """;

    // Records that name $2 as their manager lose the link; $3 now.
    internal const string ClearManager = """
        UPDATE staff_record SET manager_record_id = NULL, version = version + 1, updated_at = $3
        WHERE organization_id = $1 AND manager_record_id = $2;
        """;

    internal const string Delete = """
        DELETE FROM staff_record WHERE organization_id = $1 AND id = $2;
        """;

    internal const string SelectRetention = """
        SELECT months FROM staff_retention WHERE organization_id = $1;
        """;

    // The row is locked so that the audit names the term it replaces.
    internal const string LockRetention = """
        SELECT months FROM staff_retention WHERE organization_id = $1 FOR UPDATE;
        """;

    internal const string UpsertRetention = """
        INSERT INTO staff_retention (organization_id, months) VALUES ($1, $2)
        ON CONFLICT (organization_id) DO UPDATE SET months = EXCLUDED.months;
        """;

    internal const string DeleteRetention = """
        DELETE FROM staff_retention WHERE organization_id = $1;
        """;
}
