// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Inbox;

/// <summary>
/// Hand-written PostgreSQL statements for inbox rows, visibility and the contact profile. Every
/// statement is a compile-time constant: user input only ever travels as a parameter, and every statement is scoped by
/// <c>organization_id</c>.
/// </summary>
internal static class InboxQuerySql
{
    // $1 organization, $2 member, $3 conversation ids.
    internal const string GetRows = $"""
        SELECT {ConversationSummarySqlColumns.Head}
        {ConversationSummarySqlColumns.MemberReadState}
        {ConversationSummarySqlColumns.Tail}
        FROM omni_conversation AS c
        {ConversationSummarySqlColumns.Joins}
        {ConversationSummarySqlColumns.ReadJoin}
        WHERE c.organization_id = $1 AND c.id = ANY($3::uuid[])
        ORDER BY c.id;
        """;

    // $1 organization, $2 conversation ids. For group events: no member, so no read state is read and both columns are 0.
    internal const string GetEventRows = $"""
        SELECT {ConversationSummarySqlColumns.Head}
               0::bigint, 0,
        {ConversationSummarySqlColumns.Tail}
        FROM omni_conversation AS c
        {ConversationSummarySqlColumns.Joins}
        WHERE c.organization_id = $1 AND c.id = ANY($2::uuid[])
        ORDER BY c.id;
        """;

    // $1 organization, $2 member, $3 apply visibility, $4 conversation ids.
    internal const string ListVisibleConversationIds = $"""
        SELECT c.id
        FROM omni_conversation AS c
        {ConversationVisibilitySqlColumns.RoutingJoin}
        WHERE c.organization_id = $1
          AND c.id = ANY($4::uuid[])
          AND (NOT $3::boolean OR {ConversationVisibilitySqlColumns.VisibleToMember})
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
        SELECT ct.id, ct.display_name, COALESCE(ct.phone, ''), ct.created_by_member_id,
               COALESCE((SELECT array_agg(v.id ORDER BY v.id) FROM omni_conversation AS v WHERE v.organization_id = $1 AND v.contact_id = ct.id), ARRAY[]::uuid[])
        FROM root
        JOIN omni_contact AS ct ON ct.organization_id = $1 AND ct.id = root.id;
        """;

    // $1 organization, $2 member, $3 apply visibility, $4 contact (a root), $5 limit. The other contacts with its phone
    // number, found through ix_omni_contact_phone_digits; the stored number is already normalized. Eight digits is the
    // shortest number VietnamesePhoneDetector stores. A contact is told of when the member may see it, with the newest
    // conversation they may see, or with none when it has none.
    internal const string ListPhoneDuplicates = $"""
        SELECT ct.id, ct.display_name,
               COALESCE(v.id, '00000000-0000-0000-0000-000000000000'::uuid),
               COALESCE(v.channel_account_id, '00000000-0000-0000-0000-000000000000'::uuid),
               COALESCE(a.channel_kind, 0::smallint)
        FROM omni_contact AS me
        JOIN omni_contact AS ct
          ON ct.organization_id = $1 AND ct.phone_digits = me.phone_digits AND ct.id <> me.id
        LEFT JOIN LATERAL (
            SELECT c.id, c.channel_account_id, c.last_message_at
            FROM omni_conversation AS c
            {ConversationVisibilitySqlColumns.RoutingJoin}
            WHERE c.organization_id = $1 AND c.contact_id = ct.id
              AND (NOT $3::boolean OR {ConversationVisibilitySqlColumns.VisibleToMember})
            ORDER BY c.last_message_at DESC NULLS LAST, c.id
            LIMIT 1
        ) AS v ON true
        LEFT JOIN omni_channel_account AS a
          ON a.organization_id = $1 AND a.id = v.channel_account_id
        WHERE me.organization_id = $1 AND me.id = $4
          AND length(me.phone_digits) >= 8
          AND ct.merged_into_id IS NULL
          AND ct.erased_at IS NULL
          AND (NOT $3::boolean OR {ContactVisibilitySqlColumns.VisibleContact})
          AND NOT EXISTS (
              SELECT 1 FROM omni_conversation AS g
              WHERE g.organization_id = $1 AND g.contact_id IN (me.id, ct.id) AND g.kind = {ChannelConversationKindGroup})
        ORDER BY v.last_message_at DESC NULLS LAST, ct.id
        LIMIT $5;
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

    // $2 source roots, $3 survivor, $4 now. The survivor keeps its details and takes only what it does not have, each from
    // the source with the smallest id that has it; the birthday is taken whole. The version moves so that a form opened
    // before the merge cannot write over what arrived.
    internal const string FillSurvivorDetails = """
        UPDATE omni_contact AS t
        SET birth_day = f.birth_day, birth_month = f.birth_month, birth_year = f.birth_year, email = f.email, gender = f.gender,
            details_version = t.details_version + 1, updated_at = $4
        FROM (
            SELECT CASE WHEN me.birth_day = 0 THEN COALESCE(b.birth_day, me.birth_day) ELSE me.birth_day END AS birth_day,
                   CASE WHEN me.birth_day = 0 THEN COALESCE(b.birth_month, me.birth_month) ELSE me.birth_month END AS birth_month,
                   CASE WHEN me.birth_day = 0 THEN COALESCE(b.birth_year, me.birth_year) ELSE me.birth_year END AS birth_year,
                   CASE WHEN me.email = '' THEN COALESCE(e.email, '') ELSE me.email END AS email,
                   CASE WHEN me.gender = 0 THEN COALESCE(g.gender, me.gender) ELSE me.gender END AS gender
            FROM omni_contact AS me
            LEFT JOIN LATERAL (
                SELECT birth_day, birth_month, birth_year FROM omni_contact
                WHERE organization_id = $1 AND id = ANY($2::uuid[]) AND birth_day <> 0
                ORDER BY id LIMIT 1) AS b ON true
            LEFT JOIN LATERAL (
                SELECT email FROM omni_contact
                WHERE organization_id = $1 AND id = ANY($2::uuid[]) AND email <> ''
                ORDER BY id LIMIT 1) AS e ON true
            LEFT JOIN LATERAL (
                SELECT gender FROM omni_contact
                WHERE organization_id = $1 AND id = ANY($2::uuid[]) AND gender <> 0
                ORDER BY id LIMIT 1) AS g ON true
            WHERE me.organization_id = $1 AND me.id = $3) AS f
        WHERE t.organization_id = $1 AND t.id = $3
          AND (t.birth_day, t.birth_month, t.birth_year, t.email, t.gender)
              IS DISTINCT FROM (f.birth_day, f.birth_month, f.birth_year, f.email, f.gender);
        """;
}
