// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Identity.Audit;

/// <summary>The audit log.</summary>
internal static class AuditLogSql
{
    public const string InsertAuditLog =
        """
        INSERT INTO audit_log (
            organization_id, id, actor_member_id, target_member_id, target_session_id, action, detail_json, created_at,
            target_kind, target_id)
        VALUES ($1, $2, $3, $4, $5, $6, $7::jsonb, $8, $9, $10);
        """;

    // The detail of a change that did nothing but tie an account to a staff record.
    private const string OnlyTiesAnAccount = $$"""'{"{{AuditDetailKeys.Fields}}":["account"]}'::jsonb""";

    // What the filters match, the same for a page and for the count, so that a total never tells of a row the caller may not
    // see. $1 organization, $2 actor, $3 actions (empty = any), $4 target member, $5 from, $6 to, $7 whether the caller may
    // read staff records, $8 the action of a change of one, $9 whether the caller may see the file library.
    // Without the right to staff records the change that only tied an account to a record is left out, in SQL so that pages
    // stay full: beside the row of the new account it would tell whose record there is. Without that to the file library a
    // row of it is left out of a list filtered by a target member, which would tell whose files were seen.
    private const string Filtered =
        $"""
        a.organization_id = $1
          AND ($2::uuid IS NULL OR a.actor_member_id = $2)
          AND (cardinality($3::smallint[]) = 0 OR a.action = ANY ($3))
          AND ($4::uuid IS NULL OR a.target_member_id = $4)
          AND ($4::uuid IS NULL OR $9::boolean OR NOT (a.action BETWEEN {SqlEnumValues.AuditActionFileListViewed} AND {SqlEnumValues.AuditActionFileFiguresViewed}))
          AND ($5::timestamptz IS NULL OR a.created_at >= $5)
          AND ($6::timestamptz IS NULL OR a.created_at < $6)
          AND ($7::boolean OR a.action <> $8 OR a.detail_json IS DISTINCT FROM {OnlyTiesAnAccount})
        """;

    // $10 cursor id (null = none), $11 limit, $12 to $16 the target kinds role, organization unit, tag, quick reply and staff
    // record. Without the right to staff records a row about one has no target id and no detail; without that to the file
    // library a row of it has neither.
    // Every name is a primary-key lookup, run only for a row of its kind: subqueries, so that planning does not grow with
    // joins. A personal quick reply gives no title.
    private const string Rows =
        $"""
        SELECT a.organization_id, a.id, a.actor_member_id,
               CASE WHEN a.action BETWEEN {SqlEnumValues.AuditActionFileListViewed} AND {SqlEnumValues.AuditActionFileFiguresViewed} AND NOT $9::boolean THEN NULL ELSE a.target_member_id END,
               a.target_session_id, a.action,
               CASE WHEN a.target_kind = $16 AND NOT $7::boolean THEN NULL
                    WHEN a.action BETWEEN {SqlEnumValues.AuditActionFileListViewed} AND {SqlEnumValues.AuditActionFileFiguresViewed} AND NOT $9::boolean THEN NULL ELSE a.detail_json::text END,
               a.created_at, a.target_kind,
               CASE WHEN a.target_kind = $16 AND NOT $7::boolean THEN NULL
                    WHEN a.action BETWEEN {SqlEnumValues.AuditActionFileListViewed} AND {SqlEnumValues.AuditActionFileFiguresViewed} AND NOT $9::boolean THEN NULL ELSE a.target_id END,
               COALESCE(actor.display_name, ''),
               COALESCE(
                   tm.display_name,
                   (SELECT r.display_name FROM organization_role r
                    WHERE a.target_kind = $12 AND r.organization_id = a.organization_id AND r.id = a.target_id),
                   (SELECT u.name FROM organization_unit u
                    WHERE a.target_kind = $13 AND u.organization_id = a.organization_id AND u.id = a.target_id),
                   (SELECT t.name FROM omni_tag t
                    WHERE a.target_kind = $14 AND t.organization_id = a.organization_id AND t.id = a.target_id),
                   (SELECT q.title FROM omni_quick_reply q
                    WHERE a.target_kind = $15 AND q.organization_id = a.organization_id AND q.id = a.target_id
                      AND q.scope = {SqlEnumValues.QuickReplyScopeOrganization}),
                   '')
        FROM audit_log a
        LEFT JOIN member actor ON actor.organization_id = a.organization_id AND actor.id = a.actor_member_id
        LEFT JOIN member tm ON tm.organization_id = a.organization_id AND tm.id = a.target_member_id
            AND (NOT (a.action BETWEEN {SqlEnumValues.AuditActionFileListViewed} AND {SqlEnumValues.AuditActionFileFiguresViewed}) OR $9::boolean)
        WHERE {Filtered}
        """;

    // Newest first: the entries older than the cursor, or the newest without one.
    public const string ListAuditLog =
        $"""
        {Rows}
          AND ($10::uuid IS NULL OR a.id < $10)
        ORDER BY a.id DESC
        LIMIT $11;
        """;

    // The entries closest above the cursor, oldest first; the reader turns them round.
    public const string ListAuditLogNewer =
        $"""
        {Rows}
          AND a.id > $10
        ORDER BY a.id
        LIMIT $11;
        """;

    // $10 how far to count, one behind the cap. The order lets a narrow span of time be found by its index.
    public const string CountAuditLog =
        $"""
        SELECT count(*)
        FROM (SELECT 1 FROM audit_log a WHERE {Filtered} ORDER BY a.created_at DESC LIMIT $10) counted;
        """;
}
