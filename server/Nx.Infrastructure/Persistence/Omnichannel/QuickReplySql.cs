// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// Hand-written PostgreSQL statements for quick replies and topics. Every statement is scoped by
/// <c>organization_id</c> (forced RLS backs this up) and none is allowlisted as global.
/// </summary>
internal static class QuickReplySql
{
    internal const string ListTopics = """
        SELECT id, name, color_argb, sort_order
        FROM omni_quick_reply_topic
        WHERE organization_id = $1
        ORDER BY sort_order, name, id;
        """;

    internal const string GetTopic = """
        SELECT id, name, color_argb, sort_order
        FROM omni_quick_reply_topic
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string UpsertTopic = """
        INSERT INTO omni_quick_reply_topic (organization_id, id, name, color_argb, sort_order, created_at, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, $6)
        ON CONFLICT (organization_id, id) DO UPDATE
            SET name = EXCLUDED.name,
                color_argb = EXCLUDED.color_argb,
                sort_order = EXCLUDED.sort_order,
                updated_at = EXCLUDED.updated_at
        RETURNING id, name, color_argb, sort_order;
        """;

    internal const string ClearTopicOnQuickReplies = """
        UPDATE omni_quick_reply
        SET topic_id = NULL, updated_at = now()
        WHERE organization_id = $1 AND topic_id = $2;
        """;

    internal const string DeleteTopic = """
        DELETE FROM omni_quick_reply_topic
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string ListVisible = $"""
        SELECT id, scope, owner_member_id, topic_id, shortcut, title, body, attachment_object_ids, send_immediately, sort_order, updated_at
        FROM omni_quick_reply
        WHERE organization_id = $1 AND (scope = {QuickReplyScopeOrganization} OR (scope = {QuickReplyScopePersonal} AND owner_member_id = $2))
        ORDER BY scope, sort_order, shortcut_folded, id;
        """;

    internal const string GetQuickReply = """
        SELECT id, scope, owner_member_id, topic_id, shortcut, title, body, attachment_object_ids, send_immediately, sort_order, updated_at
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
            organization_id, id, scope, owner_member_id, topic_id, shortcut, title, body, attachment_object_ids,
            send_immediately, sort_order, created_at, updated_at, updated_by)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $12, $13)
        RETURNING id, scope, owner_member_id, topic_id, shortcut, title, body, attachment_object_ids, send_immediately, sort_order, updated_at;
        """;

    internal const string UpdateQuickReply = """
        UPDATE omni_quick_reply
        SET topic_id = $3, shortcut = $4, title = $5, body = $6, attachment_object_ids = $7,
            send_immediately = $8, sort_order = $9, updated_at = $10, updated_by = $11
        WHERE organization_id = $1 AND id = $2
        RETURNING id, scope, owner_member_id, topic_id, shortcut, title, body, attachment_object_ids, send_immediately, sort_order, updated_at;
        """;

    internal const string DeleteQuickReply = """
        DELETE FROM omni_quick_reply
        WHERE organization_id = $1 AND id = $2;
        """;
}
