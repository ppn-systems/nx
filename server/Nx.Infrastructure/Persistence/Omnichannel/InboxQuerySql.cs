// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// Hand-written PostgreSQL statements for the filtered inbox query and the contact profile. Every statement is a
/// compile-time constant: user input only ever travels as a parameter (search text is folded and LIKE-escaped by the
/// database), and every statement is scoped by <c>organization_id</c>.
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

    // $1 org, $2 caller, $3 apply visibility, $4 accounts, $5 states, $6 assignee mode (0 any, 1 me, 2 unassigned, 3 member),
    // $7 assignee member, $8 tags, $9 match all tags, $10 unread only, $11 reply (0 any, 1 unreplied, 2 read-not-replied),
    // $12 phone (0 any, 1 has, 2 none), $13 from, $14 to, $15 raw text. Each criterion is neutral when its parameter is empty.
    private const string Filters = $"""
        WHERE c.organization_id = $1
          AND (NOT $3::boolean
               OR COALESCE(rs.visibility, {VisibilityModeAll}) = {VisibilityModeAll}
               OR c.assignee_member_ids @> ARRAY[$2::uuid]
               OR (COALESCE(rs.visibility, {VisibilityModeAll}) = {VisibilityModeAssignedAndUnassigned} AND cardinality(c.assignee_member_ids) = 0))
          AND (cardinality($4::uuid[]) = 0 OR c.channel_account_id = ANY($4::uuid[]))
          AND (cardinality($5::smallint[]) = 0 OR c.state = ANY($5::smallint[]))
          AND ($6::smallint = {AssigneeFilterAny}
               OR ($6::smallint = {AssigneeFilterMe} AND c.assignee_member_ids @> ARRAY[$2::uuid])
               OR ($6::smallint = {AssigneeFilterUnassigned} AND cardinality(c.assignee_member_ids) = 0)
               OR ($6::smallint = {AssigneeFilterMember} AND c.assignee_member_ids @> ARRAY[$7::uuid]))
          AND (cardinality($8::uuid[]) = 0
               OR (NOT $9::boolean AND EXISTS (
                       SELECT 1 FROM omni_conversation_tag AS qt
                       WHERE qt.organization_id = c.organization_id AND qt.conversation_id = c.id
                         AND qt.tag_id = ANY($8::uuid[])))
               OR ($9::boolean AND (
                       SELECT count(*) FROM omni_conversation_tag AS qt
                       WHERE qt.organization_id = c.organization_id AND qt.conversation_id = c.id
                         AND qt.tag_id = ANY($8::uuid[])) = cardinality($8::uuid[])))
          AND (NOT $10::boolean OR c.last_seq > COALESCE(r.last_read_seq, 0))
          AND ($11::smallint = {ReplyFilterAny}
               OR ($11::smallint = {ReplyFilterUnreplied} AND c.waiting_since IS NOT NULL)
               OR ($11::smallint = {ReplyFilterReadNotReplied} AND c.waiting_since IS NOT NULL AND COALESCE(r.last_read_seq, 0) >= c.last_seq))
          AND ($12::smallint = {PhoneFilterAny}
               OR ($12::smallint = {PhoneFilterHasPhone} AND ct.phone_digits <> '')
               OR ($12::smallint = {PhoneFilterNoPhone} AND ct.phone_digits = ''))
          AND ($13::timestamptz IS NULL OR c.last_message_at >= $13::timestamptz)
          AND ($14::timestamptz IS NULL OR c.last_message_at <= $14::timestamptz)
          AND (q.folded = ''
               OR ct.display_name_folded % q.folded
               OR ct.display_name_folded LIKE '%' || q.pattern || '%'
               OR (q.digits <> '' AND ct.phone_digits LIKE '%' || q.digits || '%')
               OR EXISTS (SELECT 1 FROM omni_message AS qm
                          WHERE qm.organization_id = c.organization_id AND qm.conversation_id = c.id
                            AND qm.body_folded LIKE '%' || q.pattern || '%'))
        """;

    // $16 = cursor sort key (Unix ms, 0 = first page), $17 = cursor conversation id, $18 = limit + 1.
    // The sort key is truncated to milliseconds so the wire cursor is exact; ties break on the conversation id.
    internal const string QueryByLastMessage = $"""
        WITH q AS (
            SELECT nx_unaccent(lower($15::text)) AS folded,
                   replace(replace(replace(nx_unaccent(lower($15::text)), '\', '\\'), '%', '\%'), '_', '\_') AS pattern,
                   CASE WHEN length(regexp_replace($15::text, '\D', '', 'g')) >= 4
                        THEN regexp_replace($15::text, '\D', '', 'g') ELSE '' END AS digits)
        {RowSelect}
        CROSS JOIN q
        {Filters}
          AND c.last_message_at IS NOT NULL
          AND ($16::bigint = 0
               OR c.last_message_at < 'epoch'::timestamptz + $16::bigint::double precision * interval '1 millisecond'
               OR (c.last_message_at < 'epoch'::timestamptz + ($16::bigint + 1)::double precision * interval '1 millisecond'
                   AND c.id < $17::uuid))
        ORDER BY date_trunc('milliseconds', c.last_message_at) DESC, c.id DESC
        LIMIT $18::int;
        """;

    internal const string QueryByWaiting = $"""
        WITH q AS (
            SELECT nx_unaccent(lower($15::text)) AS folded,
                   replace(replace(replace(nx_unaccent(lower($15::text)), '\', '\\'), '%', '\%'), '_', '\_') AS pattern,
                   CASE WHEN length(regexp_replace($15::text, '\D', '', 'g')) >= 4
                        THEN regexp_replace($15::text, '\D', '', 'g') ELSE '' END AS digits)
        {RowSelect}
        CROSS JOIN q
        {Filters}
          AND c.waiting_since IS NOT NULL
          AND ($16::bigint = 0
               OR c.waiting_since >= 'epoch'::timestamptz + ($16::bigint + 1)::double precision * interval '1 millisecond'
               OR (c.waiting_since >= 'epoch'::timestamptz + $16::bigint::double precision * interval '1 millisecond'
                   AND c.waiting_since < 'epoch'::timestamptz + ($16::bigint + 1)::double precision * interval '1 millisecond'
                   AND c.id > $17::uuid))
        ORDER BY date_trunc('milliseconds', c.waiting_since), c.id
        LIMIT $18::int;
        """;

    // $1 org, $2 member (Empty for group events), $3 conversation ids.
    internal const string GetRows = $"""
        {RowSelect}
        WHERE c.organization_id = $1 AND c.id = ANY($3::uuid[])
        ORDER BY c.id;
        """;

    // $1 org, $2 member, $3 apply visibility, $4 conversation ids. The visibility predicate is the twin of `Filters`:
    // a change to one must change the other (the integration parity test enforces it).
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
}
