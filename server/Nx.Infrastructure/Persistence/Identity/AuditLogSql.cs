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

    // $1 organization, $2 actor, $3 action (0 = any), $4 target member, $5 from, $6 to, $7 before id, $8 limit,
    // $9 to $12 the target kinds role, organization unit, tag and quick reply.
    // Every name is a primary-key lookup, run only for a row of its kind: subqueries, so that planning does not grow with joins. A personal quick reply gives no title.
    public const string ListAuditLog =
        $"""
        SELECT a.organization_id, a.id, a.actor_member_id, a.target_member_id, a.target_session_id, a.action,
               a.detail_json::text, a.created_at, a.target_kind, a.target_id,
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
        WHERE a.organization_id = $1
          AND ($2::uuid IS NULL OR a.actor_member_id = $2)
          AND ($3::smallint = 0 OR a.action = $3)
          AND ($4::uuid IS NULL OR a.target_member_id = $4)
          AND ($5::timestamptz IS NULL OR a.created_at >= $5)
          AND ($6::timestamptz IS NULL OR a.created_at < $6)
          AND ($7::uuid IS NULL OR a.id < $7)
        ORDER BY a.id DESC
        LIMIT $8;
        """;
}
