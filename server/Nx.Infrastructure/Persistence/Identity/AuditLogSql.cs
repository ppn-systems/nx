// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Identity;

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
    private const string OnlyTiesAnAccount = """{"fields":["account"]}""";

    // $1 organization, $2 actor, $3 action (0 = any), $4 target member, $5 from, $6 to, $7 before id, $8 limit,
    // $9 to $12 the target kinds role, organization unit, tag and quick reply. $13 whether the caller may read staff
    // records, $14 the target kind of a staff record, $15 the action of a change of one. Without that right a row about a
    // staff record has no target id and no detail, and the change that only tied an account to a record is left out, in SQL
    // so that pages stay full: beside the row of the new account it would tell whose record there is.
    // $16 whether the caller may see the picture library. Without that right a row of it has no detail and no target, and it is
    // left out of a list filtered by a target member, which would tell whose pictures were seen.
    // Every name is a primary-key lookup, run only for a row of its kind: subqueries, so that planning does not grow with
    // joins. A personal quick reply gives no title.
    public const string ListAuditLog =
        $"""
        SELECT a.organization_id, a.id, a.actor_member_id,
               CASE WHEN a.action BETWEEN {SqlEnumValues.AuditActionPictureListViewed} AND {SqlEnumValues.AuditActionPictureFiguresViewed} AND NOT $16::boolean THEN NULL ELSE a.target_member_id END,
               a.target_session_id, a.action,
               CASE WHEN a.target_kind = $14 AND NOT $13::boolean THEN NULL
                    WHEN a.action BETWEEN {SqlEnumValues.AuditActionPictureListViewed} AND {SqlEnumValues.AuditActionPictureFiguresViewed} AND NOT $16::boolean THEN NULL ELSE a.detail_json::text END,
               a.created_at, a.target_kind,
               CASE WHEN a.target_kind = $14 AND NOT $13::boolean THEN NULL
                    WHEN a.action BETWEEN {SqlEnumValues.AuditActionPictureListViewed} AND {SqlEnumValues.AuditActionPictureFiguresViewed} AND NOT $16::boolean THEN NULL ELSE a.target_id END,
               COALESCE(actor.display_name, ''),
               COALESCE(
                   tm.display_name,
                   (SELECT r.display_name FROM organization_role r
                    WHERE a.target_kind = $9 AND r.organization_id = a.organization_id AND r.id = a.target_id),
                   (SELECT u.name FROM organization_unit u
                    WHERE a.target_kind = $10 AND u.organization_id = a.organization_id AND u.id = a.target_id),
                   (SELECT t.name FROM omni_tag t
                    WHERE a.target_kind = $11 AND t.organization_id = a.organization_id AND t.id = a.target_id),
                   (SELECT q.title FROM omni_quick_reply q
                    WHERE a.target_kind = $12 AND q.organization_id = a.organization_id AND q.id = a.target_id
                      AND q.scope = {SqlEnumValues.QuickReplyScopeOrganization}),
                   '')
        FROM audit_log a
        LEFT JOIN member actor ON actor.organization_id = a.organization_id AND actor.id = a.actor_member_id
        LEFT JOIN member tm ON tm.organization_id = a.organization_id AND tm.id = a.target_member_id
            AND (NOT (a.action BETWEEN {SqlEnumValues.AuditActionPictureListViewed} AND {SqlEnumValues.AuditActionPictureFiguresViewed}) OR $16::boolean)
        WHERE a.organization_id = $1
          AND ($2::uuid IS NULL OR a.actor_member_id = $2)
          AND ($3::smallint = 0 OR a.action = $3)
          AND ($4::uuid IS NULL OR a.target_member_id = $4)
          AND ($4::uuid IS NULL OR $16::boolean OR NOT (a.action BETWEEN {SqlEnumValues.AuditActionPictureListViewed} AND {SqlEnumValues.AuditActionPictureFiguresViewed}))
          AND ($5::timestamptz IS NULL OR a.created_at >= $5)
          AND ($6::timestamptz IS NULL OR a.created_at < $6)
          AND ($7::uuid IS NULL OR a.id < $7)
          AND ($13::boolean OR a.action <> $15 OR a.detail_json IS DISTINCT FROM '{OnlyTiesAnAccount}'::jsonb)
        ORDER BY a.id DESC
        LIMIT $8;
        """;
}
