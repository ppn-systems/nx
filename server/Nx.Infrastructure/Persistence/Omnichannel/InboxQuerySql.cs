// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// Hand-written PostgreSQL statements for inbox rows, visibility, the contact profile and bulk read marking. Every
/// statement is a compile-time constant: user input only ever travels as a parameter, and every statement is scoped by
/// <c>organization_id</c>.
/// </summary>
internal static class InboxQuerySql
{
    // Column order matches OmnichannelDataReaderMapper.ReadSummaryAsync (21 = has phone, 22 = last outbound time).
    private const string RowSelect = $"""
        SELECT c.organization_id, c.id, c.channel_account_id, c.contact_id, c.provider_thread_id, c.state, c.last_seq,
               c.last_message_at, c.last_inbound_at, c.assignee_member_ids, c.created_at, c.updated_at,
               ct.display_name, ct.avatar_object_id,
               COALESCE(r.last_read_seq, 0),
               (SELECT COUNT(*)::int
                FROM omni_message AS um
                WHERE um.organization_id = c.organization_id
                  AND um.conversation_id = c.id
                  AND um.direction = {MessageDirectionInbound}
                  AND um.seq > COALESCE(r.last_read_seq, 0)),
               COALESCE((SELECT left(pm.body, 120)
                         FROM omni_message AS pm
                         WHERE pm.organization_id = c.organization_id
                           AND pm.conversation_id = c.id
                           AND pm.direction <> {MessageDirectionInternalNote}
                         ORDER BY pm.seq DESC
                         LIMIT 1), ''),
               c.waiting_since, c.previous_assignee_member_ids, c.escalation_count::int,
               tg.tag_ids,
               ct.phone_digits <> '', c.last_outbound_at
        FROM omni_conversation AS c
        CROSS JOIN LATERAL (
            SELECT COALESCE(array_agg(t.tag_id ORDER BY t.tag_id), ARRAY[]::uuid[]) AS tag_ids
            FROM omni_conversation_tag AS t
            WHERE t.organization_id = c.organization_id AND t.conversation_id = c.id
        ) AS tg
        JOIN omni_contact AS ct
          ON ct.organization_id = c.organization_id AND ct.id = c.contact_id
        LEFT JOIN omni_conversation_read AS r
          ON r.organization_id = c.organization_id AND r.conversation_id = c.id AND r.member_id = $2
        LEFT JOIN omni_routing_settings AS rs
          ON rs.organization_id = c.organization_id AND rs.channel_account_id = c.channel_account_id
        """;

    // $1 organization, $2 member (Empty for group events), $3 conversation ids.
    internal const string GetRows = $"""
        {RowSelect}
        WHERE c.organization_id = $1 AND c.id = ANY($3::uuid[])
        ORDER BY c.id;
        """;

    // $1 organization, $2 member, $3 apply visibility, $4 conversation ids.
    internal const string ListVisibleConversationIds = $"""
        SELECT c.id
        FROM omni_conversation AS c
        LEFT JOIN omni_routing_settings AS rs
          ON rs.organization_id = c.organization_id AND rs.channel_account_id = c.channel_account_id
        WHERE c.organization_id = $1
          AND c.id = ANY($4::uuid[])
          AND (NOT $3::boolean
               OR COALESCE(rs.visibility, {VisibilityModeAll}) = {VisibilityModeAll}
               OR c.assignee_member_ids @> ARRAY[$2::uuid]
               OR (COALESCE(rs.visibility, {VisibilityModeAll}) = {VisibilityModeAssignedAndUnassigned} AND cardinality(c.assignee_member_ids) = 0))
        ORDER BY c.id;
        """;

    internal const string ResolveContact = """
        WITH RECURSIVE chain AS (
            SELECT c.id, c.merged_into_id, 0 AS depth
            FROM omni_contact AS c
            WHERE c.organization_id = $1 AND c.id = $2
            UNION ALL
            SELECT n.id, n.merged_into_id, chain.depth + 1
            FROM omni_contact AS n
            JOIN chain ON n.organization_id = $1 AND n.id = chain.merged_into_id
            WHERE chain.depth < 8)
        SELECT id FROM chain WHERE merged_into_id IS NULL ORDER BY depth DESC LIMIT 1;
        """;

    internal const string GetContact = """
        SELECT id, display_name, provider_display_name, COALESCE(phone, ''), phone_source, avatar_object_id, updated_at
        FROM omni_contact
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string ListContactIdentities = """
        SELECT i.channel_account_id, a.channel_kind, i.display_name, i.created_at
        FROM omni_channel_identity AS i
        JOIN omni_channel_account AS a ON a.organization_id = i.organization_id AND a.id = i.channel_account_id
        WHERE i.organization_id = $1 AND i.contact_id = $2
        ORDER BY i.created_at, i.id;
        """;

    internal const string ListContactConversationIds = """
        SELECT id
        FROM omni_conversation
        WHERE organization_id = $1 AND contact_id = $2
        ORDER BY id;
        """;

    // $3 override (NULL clears), $4 phone (NULL clears), $5 now. The effective name falls back to the provider name.
    internal const string UpdateContact = $"""
        UPDATE omni_contact
        SET display_name_override = $3::text,
            display_name = COALESCE($3::text, NULLIF(provider_display_name, ''), display_name),
            phone = $4::text,
            phone_source = CASE WHEN $4::text IS NULL THEN {ContactPhoneSourceNone} ELSE {ContactPhoneSourceAgent} END,
            updated_at = $5
        WHERE organization_id = $1 AND id = $2 AND merged_into_id IS NULL;
        """;

    internal const string BulkMarkRead = """
        INSERT INTO omni_conversation_read (organization_id, conversation_id, member_id, last_read_seq, updated_at)
        SELECT c.organization_id, c.id, $3, c.last_seq, now()
        FROM omni_conversation AS c
        LEFT JOIN omni_conversation_read AS r
          ON r.organization_id = c.organization_id AND r.conversation_id = c.id AND r.member_id = $3
        WHERE c.organization_id = $1
          AND c.id = ANY($2::uuid[])
          AND c.last_seq > COALESCE(r.last_read_seq, 0)
        ON CONFLICT (organization_id, conversation_id, member_id) DO UPDATE
            SET last_read_seq = GREATEST(omni_conversation_read.last_read_seq, EXCLUDED.last_read_seq),
                updated_at = now()
        RETURNING conversation_id;
        """;

    // Merge (all organization scoped). LockContactsForMerge: $2 uuid[]; rows come back ordered by id so concurrent merges lock in one order.
    internal const string LockContactsForMerge = """
        SELECT id
        FROM omni_contact
        WHERE organization_id = $1 AND id = ANY($2::uuid[])
        ORDER BY id
        FOR UPDATE;
        """;

    // $2 source root, $3 survivor.
    internal const string MoveIdentitiesToSurvivor = """
        UPDATE omni_channel_identity
        SET contact_id = $3
        WHERE organization_id = $1 AND contact_id = $2
        RETURNING id;
        """;

    internal const string MoveConversationsToSurvivor = """
        UPDATE omni_conversation
        SET contact_id = $3
        WHERE organization_id = $1 AND contact_id = $2
        RETURNING id;
        """;

    // $2 source roots, $3 survivor, $4 now. Re-points every contact that pointed at a source so chains stay depth 1.
    internal const string MarkContactsMerged = """
        UPDATE omni_contact
        SET merged_into_id = $3, updated_at = $4
        WHERE organization_id = $1
          AND merged_into_id IS DISTINCT FROM $3
          AND (id = ANY($2::uuid[]) OR merged_into_id = ANY($2::uuid[]));
        """;

    // $2 source roots, $3 survivor, $4 now. The survivor only takes a phone when it has none.
    internal const string FillSurvivorPhone = """
        UPDATE omni_contact AS t
        SET phone = s.phone, phone_source = s.phone_source, updated_at = $4
        FROM (
            SELECT phone, phone_source
            FROM omni_contact
            WHERE organization_id = $1 AND id = ANY($2::uuid[]) AND phone IS NOT NULL AND phone <> ''
            ORDER BY phone_source DESC, id
            LIMIT 1) AS s
        WHERE t.organization_id = $1 AND t.id = $3 AND (t.phone IS NULL OR t.phone = '');
        """;

    internal const string InsertMergeLog = """
        INSERT INTO omni_contact_merge_log
            (organization_id, id, survivor_id, merged_id, actor_member_id, identity_ids, conversation_ids, created_at)
        VALUES ($1, $2, $3, $4, $5, $6::uuid[], $7::uuid[], $8);
        """;
}
