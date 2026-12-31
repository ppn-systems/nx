// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Identity.StaffRecords;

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

    // The contract that counts is the one signed last, annexes aside; on one day the later expiry, none counting as latest.
    private const string ContractThatCounts = """
        FROM staff_contract c
        WHERE c.organization_id = $1 AND c.record_id = r.id AND c.contract_id IS NULL
        ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST, c.id DESC
        LIMIT 1
        """;

    private const string ContractExpiryExpression = $"""
        (SELECT c.expiry {ContractThatCounts})
        """;

    // Whether the person has left; never true without a leaving date. The statement provides d.today.
    private const string LeftExpression = """
        (r.leaving_date <= d.today) IS TRUE
        """;

    // The last day of the retention term; null without a leaving date or a term.
    private const string TermEndExpression = """
        (r.leaving_date + make_interval(months => (
             SELECT months FROM staff_retention WHERE organization_id = $1)))::date
        """;

    // Whether the retention term after leaving_date has passed. The statement provides d.today.
    private const string TermOverExpression = $"""
        {TermEndExpression} < d.today
        """;

    // $2 as a LIKE pattern, folded like the columns and with its own wildcards escaped.
    private const string SearchPattern = """
        '%' || replace(replace(replace(lower(nx_unaccent($2::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        """;

    // The sign-in choice of $13 on the account m, with exactly the rules of the portal; $14 is now, $20 the priority of the
    // administrator tier. Times are compared to the millisecond, as the portal receives them. Without an account m is null
    // and only "all" and "no sign-in" keep the row.
    private const string SignInExpression = $"""
        ($13::smallint = {PeopleSignInFilterAll}
         OR ($13::smallint = {PeopleSignInFilterNoSignIn} AND m.id IS NULL)
         OR ($13::smallint = {PeopleSignInFilterLocked} AND m.status = {MemberStatusDisabled})
         OR ($13::smallint = {PeopleSignInFilterNotYetIn} AND m.status <> {MemberStatusDisabled}
             AND (m.must_change_password
                  OR GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                               WHERE s.organization_id = $1 AND s.member_id = m.id)) IS NULL))
         OR ($13::smallint IN ({PeopleSignInFilterUnseen30Days}, {PeopleSignInFilterUnseen90Days}) AND m.status <> {MemberStatusDisabled}
             AND NOT EXISTS (SELECT 1 FROM device_session s
                             WHERE s.organization_id = $1 AND s.member_id = m.id AND s.revoked_at IS NULL
                               AND s.idle_expires_at > $14 AND s.absolute_expires_at > $14)
             AND date_trunc('milliseconds', GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                                                      WHERE s.organization_id = $1 AND s.member_id = m.id)))
                 < date_trunc('milliseconds', $14::timestamptz)
                   - make_interval(hours => CASE WHEN $13::smallint = {PeopleSignInFilterUnseen30Days} THEN 720 ELSE 2160 END))
         OR ($13::smallint = {PeopleSignInFilterRoleEnding} AND EXISTS (
                 SELECT 1 FROM member_role mr
                 WHERE mr.organization_id = $1 AND mr.member_id = m.id
                   AND date_trunc('milliseconds', mr.expires_at) > date_trunc('milliseconds', $14::timestamptz)
                   AND date_trunc('milliseconds', mr.expires_at) <= date_trunc('milliseconds', $14::timestamptz) + make_interval(hours => 168)))
         OR ($13::smallint = {PeopleSignInFilterElevated} AND EXISTS (
                 SELECT 1 FROM member_role mr
                 JOIN organization_role o ON o.organization_id = $1 AND o.id = mr.role_id
                 WHERE mr.organization_id = $1 AND mr.member_id = m.id
                   AND (mr.expires_at IS NULL OR mr.expires_at > $14) AND o.priority >= $20)))
        """;

    // One page of people by name: the records, with their account, and the accounts without one. Each leg takes the cursor
    // and its own limit. At one name and id a record comes before an account.
    // $2 search, $3 working only, $4 today, $5 left only, $6 after name, $7 after record, $8 after account (both null on the
    // first page), $9 missing only, $10 expiring days, $11 retention over only, $12 rows to read, $13 sign-in choice,
    // $14 now, $15 accounts without a record too, $16 only active ones, $17 the caller sees e-mails, $18 one record,
    // $19 one account, $20 administrator priority.
    internal const string ListPeople = $"""
        WITH page AS (
            (SELECT 0 AS leg, r.id AS record_id, m.id AS member_id, r.name_folded AS sort_name, r.id AS sort_id
             FROM staff_record r
             CROSS JOIN (SELECT $4::date AS today) d
             LEFT JOIN member m ON m.organization_id = $1 AND m.id = r.member_id AND m.erased_at IS NULL
             WHERE r.organization_id = $1
               AND ($18::uuid IS NULL OR r.id = $18)
               AND ($19::uuid IS NULL OR r.member_id = $19)
               AND ($2::text = '' OR r.search_folded LIKE {SearchPattern}
                    OR lower(nx_unaccent(r.email)) LIKE {SearchPattern}
                    OR m.name_search LIKE {SearchPattern}
                    OR ($17::boolean AND lower(nx_unaccent(m.email_normalized)) LIKE {SearchPattern}))
               AND (NOT $3::boolean OR NOT ({LeftExpression}))
               AND (NOT $5::boolean OR {LeftExpression})
               AND (NOT $9::boolean OR {MissingExpression} <> 0)
               AND ($10::int = 0 OR ({ContractExpiryExpression} <= $4::date + $10::int
                                     AND NOT ({LeftExpression})))
               AND (NOT $11::boolean OR {TermOverExpression})
               AND {SignInExpression}
               AND (COALESCE($7::uuid, $8::uuid) IS NULL OR (r.name_folded, r.id) > ($6::text, COALESCE($7::uuid, $8::uuid)))
             ORDER BY r.name_folded, r.id
             LIMIT $12)
            UNION ALL
            (SELECT 1, NULL::uuid, m.id, m.name_search, m.id
             FROM member m
             WHERE m.organization_id = $1 AND m.erased_at IS NULL AND $15::boolean
               AND $18::uuid IS NULL
               AND ($19::uuid IS NULL OR m.id = $19)
               AND NOT EXISTS (SELECT 1 FROM staff_record x WHERE x.organization_id = $1 AND x.member_id = m.id)
               AND (NOT $16::boolean OR m.status = {MemberStatusActive})
               AND NOT $5::boolean AND NOT $11::boolean AND $10::int = 0
               AND ($2::text = '' OR m.name_search LIKE {SearchPattern}
                    OR ($17::boolean AND lower(nx_unaccent(m.email_normalized)) LIKE {SearchPattern}))
               AND {SignInExpression}
               AND (COALESCE($7::uuid, $8::uuid) IS NULL
                    OR CASE WHEN $7::uuid IS NOT NULL THEN (m.name_search, m.id) >= ($6::text, $7::uuid)
                            ELSE (m.name_search, m.id) > ($6::text, $8::uuid) END)
             ORDER BY m.name_search, m.id
             LIMIT $12)
            ORDER BY sort_name, sort_id, leg
            LIMIT $12
        )
        SELECT p.record_id, p.member_id, COALESCE(r.name, m.display_name), p.sort_name,
               CASE WHEN r.id IS NULL THEN '' ELSE COALESCE(m.display_name, '') END,
               CASE WHEN $17::boolean THEN COALESCE(m.email_normalized, '') ELSE '' END,
               COALESCE(r.email, ''), COALESCE(r.employee_code, ''), COALESCE(r.position, ''), COALESCE(r.department, ''),
               r.leaving_date,
               {ContractExpiryExpression} AS contract_expiry,
               CASE WHEN r.id IS NULL THEN NULL ELSE {MissingExpression} END AS missing,
               m.avatar_object_id
        FROM page p
        CROSS JOIN (SELECT $4::date AS today) d
        LEFT JOIN staff_record r ON r.organization_id = $1 AND r.id = p.record_id
        LEFT JOIN member m ON m.organization_id = $1 AND m.id = p.member_id
        ORDER BY p.sort_name, p.sort_id, p.leg;
        """;

    // $3 today.
    internal const string SelectMissing = $"""
        SELECT {MissingExpression} AS missing
        FROM staff_record r
        CROSS JOIN (SELECT $3::date AS today) d
        WHERE r.organization_id = $1 AND r.id = $2;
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
               (SELECT k.check_value FROM staff_key_check k WHERE k.organization_id = $1),
               r.email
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

    // $3 name, $4 now, $5 contact e-mail.
    internal const string Insert = """
        INSERT INTO staff_record (organization_id, id, name, created_at, updated_at, email)
        VALUES ($1, $2, $3, $4, $4, $5)
        ON CONFLICT (organization_id, id) DO NOTHING;
        """;

    internal const string SelectNameAndEmail = """
        SELECT name, email FROM staff_record WHERE organization_id = $1 AND id = $2;
        """;

    // $2 account. An erased account counts as gone. The lock makes two who ensure its record, an erasure and a new link
    // wait for each other.
    internal const string LockAccountForRecord = """
        SELECT erased_at IS NOT NULL, display_name FROM member WHERE organization_id = $1 AND id = $2 FOR NO KEY UPDATE;
        """;

    // $2 account.
    internal const string SelectByAccount = """
        SELECT id FROM staff_record WHERE organization_id = $1 AND member_id = $2;
        """;

    // $3 account, $4 name, $5 now.
    internal const string InsertForAccount = """
        INSERT INTO staff_record (organization_id, id, member_id, name, created_at, updated_at)
        VALUES ($1, $2, $3, $4, $5, $5)
        ON CONFLICT (organization_id, id) DO NOTHING;
        """;

    // $3 account, $4 now.
    internal const string LinkAccount = """
        UPDATE staff_record SET member_id = $3, version = version + 1, updated_at = $4
        WHERE organization_id = $1 AND id = $2;
        """;

    // $2 record: whether another record names it as its manager.
    internal const string IsManager = """
        SELECT EXISTS (SELECT 1 FROM staff_record WHERE organization_id = $1 AND manager_record_id = $2);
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
            updated_at = $34,
            email = $35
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

    // What is due on d.today, at most one row of each kind per record. An expiry is the last valid day. A paper is told
    // 30 days ahead; a contract at most 30, for probation 7, and never more than a quarter of the days from signing to
    // expiry. The retention term is due on the first day the record may be deleted for it, and never under a legal hold.
    private const string ReminderItems = $"""
        SELECT r.id AS record_id, {StaffReminderKindContract}::smallint AS kind, k.expiry AS due,
               k.contract_type = {StaffContractTypeProbation} AS probation
        FROM staff_record r
        CROSS JOIN d
        CROSS JOIN LATERAL (SELECT c.contract_type, c.signing_date, c.expiry {ContractThatCounts}) k
        WHERE r.organization_id = $1 AND NOT ({LeftExpression}) AND k.expiry IS NOT NULL
          AND d.today >= k.expiry - LEAST(
                  CASE WHEN k.contract_type = {StaffContractTypeProbation} THEN 7 ELSE 30 END,
                  GREATEST(1, (k.expiry - k.signing_date) / 4))
        UNION ALL
        SELECT r.id, {StaffReminderKindPaper}::smallint, r.paper_expiry, false
        FROM staff_record r
        CROSS JOIN d
        WHERE r.organization_id = $1 AND NOT ({LeftExpression}) AND d.today >= r.paper_expiry - 30
        UNION ALL
        SELECT r.id, {StaffReminderKindRetention}::smallint, {TermEndExpression} + 1, false
        FROM staff_record r
        CROSS JOIN d
        WHERE r.organization_id = $1 AND {TermOverExpression}
          AND NOT (SELECT o.legal_hold FROM organization o WHERE o.id = $1)
        """;

    // The items with whether each is hidden: the due date that was hidden is still the one, and the day of return is ahead.
    private const string Reminders = $"""
        SELECT i.record_id, i.kind, i.due, i.probation,
               CASE WHEN h.due_date = i.due AND d.today < h.return_date THEN h.return_date END AS hidden_until,
               i.kind = {StaffReminderKindRetention} OR i.due < d.today AS over
        FROM ({ReminderItems}) i
        CROSS JOIN d
        LEFT JOIN staff_record_reminder h ON h.organization_id = $1 AND h.record_id = i.record_id AND h.kind = i.kind
        """;

    // $2 today.
    internal const string CountReminders = $"""
        WITH d AS (SELECT $2::date AS today)
        SELECT q.kind,
               count(*) FILTER (WHERE q.hidden_until IS NULL)::int,
               count(*) FILTER (WHERE q.hidden_until IS NULL AND q.over)::int,
               count(*) FILTER (WHERE q.hidden_until IS NOT NULL)::int
        FROM ({Reminders}) q
        GROUP BY q.kind
        ORDER BY q.kind;
        """;

    // $2 today, $3 kind or 0 for all, $4 the hidden ones, $5 after due date (null on the first page), $6 after record,
    // $7 after kind, $8 rows to read.
    internal const string ListReminders = $"""
        WITH d AS (SELECT $2::date AS today),
        page AS (
            SELECT q.record_id, q.kind, q.due, q.probation, q.hidden_until
            FROM ({Reminders}) q
            WHERE ($3::smallint = {StaffReminderKindNotGiven} OR q.kind = $3::smallint)
              AND (q.hidden_until IS NOT NULL) = $4::boolean
              AND ($5::date IS NULL OR (q.due, q.record_id, q.kind) > ($5::date, $6::uuid, $7::smallint))
            ORDER BY q.due, q.record_id, q.kind
            LIMIT $8
        )
        SELECT p.record_id, r.name, r.employee_code, p.kind, p.probation, p.due, p.hidden_until
        FROM page p
        JOIN staff_record r ON r.organization_id = $1 AND r.id = p.record_id
        ORDER BY p.due, p.record_id, p.kind;
        """;

    // $2 today, $3 record, $4 kind.
    internal const string SelectReminder = $"""
        WITH d AS (SELECT $2::date AS today)
        SELECT q.record_id, r.name, r.employee_code, q.kind, q.probation, q.due, q.hidden_until
        FROM ({Reminders}) q
        JOIN staff_record r ON r.organization_id = $1 AND r.id = q.record_id
        WHERE q.record_id = $3 AND q.kind = $4;
        """;

    // $3 kind, $4 due date, $5 day of return.
    internal const string HideReminder = """
        INSERT INTO staff_record_reminder (organization_id, record_id, kind, due_date, return_date)
        VALUES ($1, $2, $3, $4, $5)
        ON CONFLICT (organization_id, record_id, kind) DO UPDATE
        SET due_date = EXCLUDED.due_date, return_date = EXCLUDED.return_date;
        """;

    internal const string ShowReminder = """
        DELETE FROM staff_record_reminder WHERE organization_id = $1 AND record_id = $2 AND kind = $3;
        """;

    // $2 today: whether somebody has left, the retention term and the legal hold.
    internal const string SelectReminderSilence = $"""
        SELECT EXISTS (SELECT 1 FROM staff_record r
                       CROSS JOIN (SELECT $2::date AS today) d
                       WHERE r.organization_id = $1 AND {LeftExpression}),
               COALESCE((SELECT t.months FROM staff_retention t WHERE t.organization_id = $1), 0),
               o.legal_hold
        FROM organization o
        WHERE o.id = $1;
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
