// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// Hand-written PostgreSQL statements for inbox rows, visibility and the contact profile. Every
/// statement is a compile-time constant: user input only ever travels as a parameter, and every statement is scoped by
/// <c>organization_id</c>.
/// </summary>
internal static class InboxQuerySql
{
    // Column order matches OmnichannelDataReaderMapper.ReadSummaryAsync (21 = has phone, 22 = last outbound time, 23 = kind, 24 = group member count, 25 = pinned, 26 = muted until, 27 = manual unread, 28 = channel kind, 29 = change cursor).
    // RowHead, then the two read-state columns (last read sequence, unread count), then RowBody.
    private const string RowHead = """
        SELECT c.organization_id, c.id, c.channel_account_id, c.contact_id, c.provider_thread_id, c.state, c.last_seq,
               c.last_message_at, c.last_inbound_at, c.assignee_member_ids, c.created_at, c.updated_at,
               ct.display_name, ct.avatar_object_id,
        """;

    private const string RowBody = $"""
               COALESCE((SELECT CASE WHEN pm.recalled_at IS NULL THEN left(pm.body, 120) ELSE '' END
                         FROM omni_message AS pm
                         WHERE pm.organization_id = c.organization_id
                           AND pm.conversation_id = c.id
                           AND pm.direction <> {MessageDirectionInternalNote}
                         ORDER BY pm.seq DESC
                         LIMIT 1), ''),
               c.waiting_since, c.previous_assignee_member_ids, c.escalation_count::int,
               tg.tag_ids,
               ct.phone_digits <> '', c.last_outbound_at, c.kind, c.group_member_count,
               COALESCE(mk.pinned, false), mk.muted_until, COALESCE(mk.manual_unread, false),
               a.channel_kind,
               (SELECT COALESCE(max(mm.mod_seq), 0) FROM omni_message_change AS mm
                 WHERE mm.organization_id = c.organization_id AND mm.conversation_id = c.id)
        FROM omni_conversation AS c
        CROSS JOIN LATERAL (
            SELECT COALESCE(array_agg(t.tag_id ORDER BY t.tag_id), ARRAY[]::uuid[]) AS tag_ids
            FROM omni_conversation_tag AS t
            WHERE t.organization_id = c.organization_id AND t.conversation_id = c.id
        ) AS tg
        JOIN omni_contact AS ct
          ON ct.organization_id = c.organization_id AND ct.id = c.contact_id
        JOIN omni_channel_account AS a
          ON a.organization_id = c.organization_id AND a.id = c.channel_account_id
        LEFT JOIN omni_conversation_marker AS mk
          ON mk.organization_id = c.organization_id AND mk.conversation_id = c.id
        """;

    // $1 organization, $2 member, $3 conversation ids. The unread count is capped at 100, as in SyncRooms.
    internal const string GetRows = $"""
        {RowHead}
               COALESCE(r.last_read_seq, 0),
               (SELECT COUNT(*)::int
                FROM (SELECT 1
                      FROM omni_message AS um
                      WHERE um.organization_id = c.organization_id
                        AND um.conversation_id = c.id
                        AND um.direction = {MessageDirectionInbound}
                        AND um.seq > COALESCE(r.last_read_seq, 0)
                      LIMIT 100) AS unread_sub),
        {RowBody}
        LEFT JOIN omni_conversation_read AS r
          ON r.organization_id = c.organization_id AND r.conversation_id = c.id AND r.member_id = $2
        WHERE c.organization_id = $1 AND c.id = ANY($3::uuid[])
        ORDER BY c.id;
        """;

    // $1 organization, $2 conversation ids. For group events: no member, so no read state is read and both columns are 0.
    internal const string GetEventRows = $"""
        {RowHead}
               0::bigint, 0,
        {RowBody}
        WHERE c.organization_id = $1 AND c.id = ANY($2::uuid[])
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

    // Hop cap of the merge-chain walk: a longer chain or a cycle resolves to no root (InboxContactMergeChainIntegrationTests).
    // Nested type, not a field here: SqlTenantIsolationGuardTests treats every string const on a *Sql type as a full statement.
    private static class MergeChainCap
    {
        internal const string MaxChainHops = "8";
    }

    // Recursive merge-chain walk of GetContactProfile; ends at the closing parenthesis of the chain CTE.
    private const string ResolveChain = $"""
        WITH RECURSIVE chain AS (
            SELECT c.id, c.merged_into_id, 0 AS depth
            FROM omni_contact AS c
            WHERE c.organization_id = $1 AND c.id = $2
            UNION ALL
            SELECT n.id, n.merged_into_id, chain.depth + 1
            FROM omni_contact AS n
            JOIN chain ON n.organization_id = $1 AND n.id = chain.merged_into_id
            WHERE chain.depth < {MergeChainCap.MaxChainHops})
        """;

    // Set-based variant of ResolveChain: seeded from an id array and carrying the starting id through the walk.
    private const string ResolveChains = $"""
        WITH RECURSIVE chain AS (
            SELECT c.id AS start_id, c.id, c.merged_into_id, 0 AS depth
            FROM omni_contact AS c
            WHERE c.organization_id = $1 AND c.id = ANY($2::uuid[])
            UNION ALL
            SELECT chain.start_id, n.id, n.merged_into_id, chain.depth + 1
            FROM omni_contact AS n
            JOIN chain ON n.organization_id = $1 AND n.id = chain.merged_into_id
            WHERE chain.depth < {MergeChainCap.MaxChainHops})
        """;

    // $1 organization, $2 contact ids; one row per id that reaches a root within the cap.
    internal const string ResolveContacts = $"""
        {ResolveChains}
        SELECT start_id, id FROM chain WHERE merged_into_id IS NULL;
        """;

    // $1 organization, $2 contact id. Says why UpdateContact wrote no row.
    internal const string IsContactMerged = """
        SELECT merged_into_id IS NOT NULL FROM omni_contact WHERE organization_id = $1 AND id = $2;
        """;

    // $1 organization, $2 contact id (any id on a merge chain)
    internal const string GetContactProfile = $"""
        {ResolveChain},
        root AS (SELECT id FROM chain WHERE merged_into_id IS NULL ORDER BY depth DESC LIMIT 1)
        SELECT ct.id, ct.display_name, ct.provider_display_name, COALESCE(ct.phone, ''), ct.phone_source, ct.avatar_object_id, ct.updated_at,
               COALESCE((SELECT array_agg(v.id ORDER BY v.id) FROM omni_conversation AS v WHERE v.organization_id = $1 AND v.contact_id = ct.id), ARRAY[]::uuid[])
        FROM root
        JOIN omni_contact AS ct ON ct.organization_id = $1 AND ct.id = root.id;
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

    // Merge (all organization scoped). Lock order: conversations, then contacts, the order every writer that holds a
    // conversation and then touches its contact already has. Both statements lock in id order; tag writes do the same.
    // $2 survivor and source roots.
    internal const string LockConversationsForMerge = """
        SELECT id
        FROM omni_conversation
        WHERE organization_id = $1 AND contact_id = ANY($2::uuid[])
        ORDER BY id
        FOR NO KEY UPDATE;
        """;

    // $2 survivor and source roots; the second column is true for a group. Read after the contact locks: no
    // conversation can join a locked contact any more.
    internal const string ListConversationsOfContacts = $"""
        SELECT id, kind = {ChannelConversationKindGroup}
        FROM omni_conversation
        WHERE organization_id = $1 AND contact_id = ANY($2::uuid[]);
        """;

    // LockContactsForMerge: $2 uuid[]; rows come back ordered by id so concurrent merges lock in one order.
    internal const string LockContactsForMerge = """
        SELECT id, erased_at IS NOT NULL
        FROM omni_contact
        WHERE organization_id = $1 AND id = ANY($2::uuid[])
        ORDER BY id
        FOR UPDATE;
        """;

    // $1 organization, $2 source roots, $3 survivor, $4 actor, $5 now, $6 one merge-log id per source root (positionally parallel to $2).
    // Re-points identities and conversations of every source and writes one merge-log row per source in one statement.
    internal const string MoveSourcesToSurvivor = """
        WITH src AS (
            SELECT s.root_id, s.log_id
            FROM unnest($2::uuid[], $6::uuid[]) AS s(root_id, log_id)),
        moved_identity AS (
            UPDATE omni_channel_identity AS i
            SET contact_id = $3::uuid
            FROM src
            WHERE i.organization_id = $1 AND i.contact_id = src.root_id
            RETURNING i.id, src.root_id),
        moved_conversation AS (
            UPDATE omni_conversation AS c
            SET contact_id = $3::uuid
            FROM src
            WHERE c.organization_id = $1 AND c.contact_id = src.root_id
            RETURNING c.id, src.root_id),
        logged AS (
            INSERT INTO omni_contact_merge_log
                (organization_id, id, survivor_id, merged_id, actor_member_id, identity_ids, conversation_ids, created_at)
            SELECT $1::uuid, src.log_id, $3::uuid, src.root_id, $4::uuid,
                   COALESCE((SELECT array_agg(mi.id ORDER BY mi.id) FROM moved_identity AS mi WHERE mi.root_id = src.root_id), ARRAY[]::uuid[]),
                   COALESCE((SELECT array_agg(mc.id ORDER BY mc.id) FROM moved_conversation AS mc WHERE mc.root_id = src.root_id), ARRAY[]::uuid[]),
                   $5::timestamptz
            FROM src
            RETURNING 1)
        SELECT mc.id FROM moved_conversation AS mc ORDER BY mc.id;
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
}
