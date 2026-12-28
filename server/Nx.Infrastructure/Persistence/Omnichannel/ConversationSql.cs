// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>Hand-written PostgreSQL statements for conversation reads, the member inbox, read position and assignees.</summary>
internal static class ConversationSql
{
    private const string ConversationColumns = """
        organization_id, id, channel_account_id, contact_id, provider_thread_id, state, last_seq, last_message_at,
               last_inbound_at, assignee_member_ids, created_at, updated_at,
               waiting_since, previous_assignee_member_ids, escalation_count::int, kind, group_member_count,
               (SELECT COALESCE(max(mm.mod_seq), 0) FROM omni_message_change AS mm
                 WHERE mm.organization_id = omni_conversation.organization_id AND mm.conversation_id = omni_conversation.id)
        """;

    // Column order matches OmnichannelDataReaderMapper.ReadSummaryAsync (23 = kind, 24 = group member count, 25 = pinned, 26 = muted until, 27 = manual unread, 28 = channel kind, 29 = change cursor).
    // The unread count is capped at 100 like SyncRooms: clients show anything above 99 as "99+".
    private const string SummaryColumns = $"""
        SELECT c.organization_id, c.id, c.channel_account_id, c.contact_id, c.provider_thread_id, c.state, c.last_seq,
               c.last_message_at, c.last_inbound_at, c.assignee_member_ids, c.created_at, c.updated_at,
               ct.display_name, ct.avatar_object_id,
               COALESCE(r.last_read_seq, 0),
               (SELECT COUNT(*)::int
                FROM (SELECT 1
                      FROM omni_message AS um
                      WHERE um.organization_id = c.organization_id
                        AND um.conversation_id = c.id
                        AND um.direction = {MessageDirectionInbound}
                        AND um.seq > COALESCE(r.last_read_seq, 0)
                      LIMIT 100) AS unread_sub),
               COALESCE((SELECT CASE WHEN pm.recalled_at IS NULL THEN left(pm.body, 120) ELSE '' END
                         FROM omni_message AS pm
                         WHERE pm.organization_id = c.organization_id
                           AND pm.conversation_id = c.id
                           AND pm.direction <> {MessageDirectionInternalNote}
                         ORDER BY pm.seq DESC
                         LIMIT 1), ''),
               c.waiting_since, c.previous_assignee_member_ids, c.escalation_count::int,
               tg.tag_ids, ct.phone_digits <> '', c.last_outbound_at, c.kind, c.group_member_count,
               COALESCE(mk.pinned, false), mk.muted_until, COALESCE(mk.manual_unread, false),
               a.channel_kind,
               (SELECT COALESCE(max(mm.mod_seq), 0) FROM omni_message_change AS mm
                 WHERE mm.organization_id = c.organization_id AND mm.conversation_id = c.id)
        """;

    // Joins onto a source aliased c that holds omni_conversation rows.
    private const string SummaryJoins = """
        CROSS JOIN LATERAL (
            SELECT COALESCE(array_agg(t.tag_id ORDER BY t.tag_id), ARRAY[]::uuid[]) AS tag_ids
            FROM omni_conversation_tag AS t
            WHERE t.organization_id = c.organization_id AND t.conversation_id = c.id
        ) AS tg
        JOIN omni_contact AS ct
          ON ct.organization_id = c.organization_id AND ct.id = c.contact_id
        JOIN omni_channel_account AS a
          ON a.organization_id = c.organization_id AND a.id = c.channel_account_id
        LEFT JOIN omni_conversation_read AS r
          ON r.organization_id = c.organization_id AND r.conversation_id = c.id AND r.member_id = $2
        LEFT JOIN omni_conversation_marker AS mk
          ON mk.organization_id = c.organization_id AND mk.conversation_id = c.id
        """;

    internal const string GetConversation = $"""
        SELECT {ConversationColumns}
        FROM omni_conversation
        WHERE organization_id = $1 AND id = $2;
        """;

    // The columns of GetConversation, then the account's visibility (18), mode (19) and first-replier claim (20); all
    // three are null together for an account without a settings row.
    internal const string GetRoutedConversation = $"""
        SELECT {ConversationColumns},
               rs.visibility, rs.mode, rs.auto_assign_first_replier
        FROM omni_conversation
        LEFT JOIN LATERAL (
            SELECT s.visibility, s.mode, s.auto_assign_first_replier
            FROM omni_routing_settings AS s
            WHERE s.organization_id = omni_conversation.organization_id AND s.channel_account_id = omni_conversation.channel_account_id
        ) AS rs ON true
        WHERE organization_id = $1 AND id = $2;
        """;

    // $4 = apply the inbox visibility mode (callers without the assign permission). The page is chosen first, along
    // ix_omni_conversation_inbox, so tags, preview and counts are read only for the rows of the page.
    internal const string ListConversationsForMember = $"""
        {SummaryColumns}
        FROM (
            SELECT c.*
            FROM omni_conversation AS c
            LEFT JOIN omni_routing_settings AS rs
              ON rs.organization_id = c.organization_id AND rs.channel_account_id = c.channel_account_id
            WHERE c.organization_id = $1
              AND (NOT $4
                   OR COALESCE(rs.visibility, {VisibilityModeAll}) = {VisibilityModeAll}
                   OR c.assignee_member_ids @> ARRAY[$2]::uuid[]
                   OR (COALESCE(rs.visibility, {VisibilityModeAll}) = {VisibilityModeAssignedAndUnassigned} AND cardinality(c.assignee_member_ids) = 0))
            ORDER BY c.last_message_at DESC NULLS LAST, c.id
            LIMIT $3
        ) AS c
        {SummaryJoins}
        ORDER BY c.last_message_at DESC NULLS LAST, c.id;
        """;

    internal const string GetConversationSummary = $"""
        {SummaryColumns}
        FROM omni_conversation AS c
        {SummaryJoins}
        WHERE c.organization_id = $1 AND c.id = $3;
        """;

    internal const string MarkConversationRead = """
        INSERT INTO omni_conversation_read (organization_id, conversation_id, member_id, last_read_seq, updated_at)
        SELECT c.organization_id, c.id, $3, GREATEST(0, LEAST($4, c.last_seq)), now()
        FROM omni_conversation AS c
        WHERE c.organization_id = $1 AND c.id = $2
        ON CONFLICT (organization_id, conversation_id, member_id) DO UPDATE
            SET last_read_seq = GREATEST(omni_conversation_read.last_read_seq, EXCLUDED.last_read_seq),
                updated_at = now()
        RETURNING last_read_seq;
        """;

    // The same row lock the update below takes, so that the assignees it replaces are the ones read here.
    internal const string LockConversationAssignees = """
        SELECT assignee_member_ids
        FROM omni_conversation
        WHERE organization_id = $1 AND id = $2
        FOR NO KEY UPDATE;
        """;

    internal const string SetConversationAssignees = """
        UPDATE omni_conversation
        SET previous_assignee_member_ids = CASE
                WHEN cardinality(assignee_member_ids) > 0 THEN assignee_member_ids
                ELSE previous_assignee_member_ids END,
            assignee_member_ids = $3,
            updated_at = $4
        WHERE organization_id = $1 AND id = $2;
        """;
}
