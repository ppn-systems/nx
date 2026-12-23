// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// Hand-written PostgreSQL statements for quick replies. Every statement is scoped by
/// <c>organization_id</c> (forced RLS backs this up) and none is allowlisted as global.
/// </summary>
internal static class QuickReplySql
{
    internal const string ListVisible = $"""
        SELECT id, scope, owner_member_id, shortcut, title, body, attachment_object_ids, send_immediately, sort_order, updated_at
        FROM omni_quick_reply
        WHERE organization_id = $1 AND (scope = {QuickReplyScopeOrganization} OR (scope = {QuickReplyScopePersonal} AND owner_member_id = $2))
        ORDER BY scope, sort_order, shortcut_folded, id;
        """;

    internal const string GetQuickReply = """
        SELECT id, scope, owner_member_id, shortcut, title, body, attachment_object_ids, send_immediately, sort_order, updated_at
        FROM omni_quick_reply
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    internal const string CountScope = """
        SELECT count(*)
        FROM omni_quick_reply
        WHERE organization_id = $1 AND scope = $2 AND ($3::uuid IS NULL OR owner_member_id = $3);
        """;

    internal const string InsertQuickReply = """
        INSERT INTO omni_quick_reply (
            organization_id, id, scope, owner_member_id, shortcut, title, body, attachment_object_ids,
            send_immediately, sort_order, created_at, updated_at, updated_by)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $11, $12)
        RETURNING id, scope, owner_member_id, shortcut, title, body, attachment_object_ids, send_immediately, sort_order, updated_at;
        """;

    internal const string UpdateQuickReply = """
        UPDATE omni_quick_reply
        SET shortcut = $3, title = $4, body = $5, attachment_object_ids = $6,
            send_immediately = $7, sort_order = $8, updated_at = $9, updated_by = $10
        WHERE organization_id = $1 AND id = $2
        RETURNING id, scope, owner_member_id, shortcut, title, body, attachment_object_ids, send_immediately, sort_order, updated_at;
        """;

    internal const string DeleteQuickReply = """
        DELETE FROM omni_quick_reply
        WHERE organization_id = $1 AND id = $2
        RETURNING attachment_object_ids;
        """;
}
