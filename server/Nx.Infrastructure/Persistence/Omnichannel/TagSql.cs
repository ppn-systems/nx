// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// Hand-written PostgreSQL statements for conversation tags. Every statement is scoped by <c>organization_id</c>
/// (forced RLS backs this up) and none is allowlisted as global.
/// </summary>
internal static class TagSql
{
    internal const string ListActive = """
        SELECT id, name, color_argb, sort_order, archived, created_at, updated_at
        FROM omni_tag
        WHERE organization_id = $1 AND NOT archived
        ORDER BY sort_order, name_folded, id;
        """;

    internal const string ListAll = """
        SELECT id, name, color_argb, sort_order, archived, created_at, updated_at
        FROM omni_tag
        WHERE organization_id = $1
        ORDER BY archived, sort_order, name_folded, id;
        """;

    internal const string GetTag = """
        SELECT id, name, color_argb, sort_order, archived, created_at, updated_at
        FROM omni_tag
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    internal const string CountActive = """
        SELECT count(*)
        FROM omni_tag
        WHERE organization_id = $1 AND NOT archived;
        """;

    internal const string InsertTag = """
        INSERT INTO omni_tag (organization_id, id, name, color_argb, sort_order, archived, created_at, updated_at, created_by)
        VALUES ($1, $2, $3, $4, COALESCE((SELECT max(sort_order) + 1 FROM omni_tag WHERE organization_id = $1), 0), false, $5, $5, $6)
        RETURNING id, name, color_argb, sort_order, archived, created_at, updated_at;
        """;

    internal const string UpdateTag = """
        UPDATE omni_tag
        SET name = $3, color_argb = $4, updated_at = $5
        WHERE organization_id = $1 AND id = $2
        RETURNING id, name, color_argb, sort_order, archived, created_at, updated_at;
        """;

    internal const string SetArchived = """
        UPDATE omni_tag
        SET archived = $3, updated_at = $4
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string CountTags = """
        SELECT count(*)
        FROM omni_tag
        WHERE organization_id = $1 AND id = ANY($2::uuid[]);
        """;

    // Serializes tag writes per conversation, so two of them cannot both pass the tag limit. Ordered to avoid deadlocks.
    internal const string LockConversations = """
        SELECT id
        FROM omni_conversation
        WHERE organization_id = $1 AND id = ANY($2::uuid[])
        ORDER BY id
        FOR NO KEY UPDATE;
        """;

    internal const string CountConversationsOverTagLimit = """
        SELECT count(*)
        FROM (
            SELECT conversation_id
            FROM omni_conversation_tag
            WHERE organization_id = $1 AND conversation_id = ANY($2::uuid[])
            GROUP BY conversation_id
            HAVING count(*) > $3
        ) AS over_limit;
        """;

    internal const string GetConversationTagIds = """
        SELECT conversation_id, tag_id
        FROM omni_conversation_tag
        WHERE organization_id = $1 AND conversation_id = ANY($2::uuid[])
        ORDER BY conversation_id, added_at, tag_id;
        """;

    // Removes active tags only: whether a tag is archived is decided here, not from a catalog read earlier.
    internal const string DeleteActiveConversationTagsExcept = """
        DELETE FROM omni_conversation_tag AS ct
        USING omni_tag AS t
        WHERE ct.organization_id = $1 AND ct.conversation_id = $2 AND NOT (ct.tag_id = ANY($3::uuid[]))
          AND t.organization_id = ct.organization_id AND t.id = ct.tag_id AND NOT t.archived;
        """;

    // The inserts attach active tags only, decided here like the delete above; CountAttached then tells whether every
    // requested tag is on every conversation.
    internal const string InsertConversationTags = """
        INSERT INTO omni_conversation_tag (organization_id, conversation_id, tag_id, added_by, added_at)
        SELECT $1, $2, t.id, $4, $5
        FROM omni_tag AS t
        WHERE t.organization_id = $1 AND t.id = ANY($3::uuid[]) AND NOT t.archived
        ON CONFLICT (organization_id, conversation_id, tag_id) DO NOTHING;
        """;

    internal const string BulkInsert = """
        INSERT INTO omni_conversation_tag (organization_id, conversation_id, tag_id, added_by, added_at)
        SELECT $1, c, t.id, $4, $5
        FROM unnest($2::uuid[]) AS c
        CROSS JOIN omni_tag AS t
        WHERE t.organization_id = $1 AND t.id = ANY($3::uuid[]) AND NOT t.archived
        ON CONFLICT (organization_id, conversation_id, tag_id) DO NOTHING
        RETURNING conversation_id;
        """;

    internal const string CountAttached = """
        SELECT count(*)
        FROM omni_conversation_tag
        WHERE organization_id = $1 AND conversation_id = ANY($2::uuid[]) AND tag_id = ANY($3::uuid[]);
        """;

    internal const string BulkDelete = """
        DELETE FROM omni_conversation_tag
        WHERE organization_id = $1 AND conversation_id = ANY($2::uuid[]) AND tag_id = ANY($3::uuid[])
        RETURNING conversation_id;
        """;
}
