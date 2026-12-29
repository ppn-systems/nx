// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// The book of all customers. Every statement is scoped by <c>organization_id</c>, and who sees a contact is part of it, so a
/// page is full when enough visible customers exist and a count tells of no other. A page is chosen first and only its rows
/// are then read in full. What a row or a filter takes from conversations, it takes from those the member sees.
/// </summary>
/// <remarks>
/// <c>$1</c> organization, <c>$2</c> member, <c>$3</c> apply visibility, <c>$4</c> name text, <c>$5</c> phone digits,
/// <c>$6</c> step, <c>$7</c> tags, <c>$8</c> member in charge, <c>$9</c> nobody in charge, <c>$10</c> has a phone,
/// <c>$11</c> channel accounts, <c>$12</c> has bought, <c>$13</c> added from, <c>$14</c> added to; a NULL or false leaves its
/// condition out of the plan. In a page: <c>$15</c> limit, <c>$16</c> contact of the last row read (NULL = the first page),
/// <c>$17</c> that row was in the second segment, <c>$18</c> its value in the order. Two segments, each walked from where
/// the page starts: customers with a value and then those without one.
/// </remarks>
internal static class CustomerBookSql
{
    // The nested type keeps these fragments away from SqlTenantIsolationGuardTests, which reads every string const of a *Sql
    // type as a whole statement. They read omni_contact aliased ct.
    private static class Conditions
    {
        internal const string Name = "ct.name_folded";

        // The name the last row of the page before has now.
        internal const string AfterName = """
            (SELECT a.name_folded FROM omni_contact AS a WHERE a.organization_id = $1 AND a.id = $16::uuid)
            """;

        // The conversations of the contact that the member sees.
        private const string Seen = $"""
            FROM omni_conversation AS c
            {ConversationVisibilitySqlColumns.RoutingJoin}
            WHERE c.organization_id = $1 AND c.contact_id = ct.id
              AND (NOT $3::boolean OR {ConversationVisibilitySqlColumns.VisibleToMember})
            """;

        private const string SeenTagged = $"""
            FROM omni_conversation AS c
            {ConversationVisibilitySqlColumns.RoutingJoin}
            JOIN omni_conversation_tag AS t ON t.organization_id = $1 AND t.conversation_id = c.id
            WHERE c.organization_id = $1 AND c.contact_id = ct.id
              AND (NOT $3::boolean OR {ConversationVisibilitySqlColumns.VisibleToMember})
            """;

        // The same conversations, of every contact at once. A filter that takes these as one array starts from what it
        // looks for, where a test per contact would read the whole book.
        private const string SeenOfAll = $"""
            FROM omni_conversation AS c
            {ConversationVisibilitySqlColumns.RoutingJoin}
            WHERE c.organization_id = $1
              AND (NOT $3::boolean OR {ConversationVisibilitySqlColumns.VisibleToMember})
            """;

        private const string TaggedOfAll = $"""
            FROM omni_conversation_tag AS t
            JOIN omni_conversation AS c ON c.organization_id = $1 AND c.id = t.conversation_id
            {ConversationVisibilitySqlColumns.RoutingJoin}
            WHERE t.organization_id = $1
              AND (NOT $3::boolean OR {ConversationVisibilitySqlColumns.VisibleToMember})
            """;

        private const string Won = $"""
            FROM omni_deal AS w WHERE w.organization_id = $1 AND w.contact_id = ct.id AND w.outcome = {DealOutcomeWon}
            """;

        internal const string NeverBought = $"NOT EXISTS (SELECT 1 {Won})";

        // A group is not a person. "Nobody in charge" asks per contact with a scalar subquery: NOT EXISTS beside an OR
        // hashes every assigned conversation of the organization before the first row.
        internal const string Filters = $"""
            ct.organization_id = $1 AND ct.merged_into_id IS NULL AND ct.erased_at IS NULL
            AND NOT EXISTS (SELECT 1 FROM omni_conversation AS g
                            WHERE g.organization_id = $1 AND g.contact_id = ct.id AND g.kind = {ChannelConversationKindGroup})
            AND (NOT $3::boolean OR {ContactVisibilitySqlColumns.VisibleContact})
            AND ($4::text IS NULL
                 OR ct.name_folded LIKE '%' || replace(replace(replace(lower(nx_unaccent($4::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
                 OR ct.phone_digits LIKE '%' || $5::text || '%')
            AND ($6::uuid IS NULL OR EXISTS (
                    SELECT 1 FROM omni_deal AS d
                    WHERE d.organization_id = $1 AND d.contact_id = ct.id AND d.outcome = {DealOutcomeOpen} AND d.stage_id = $6::uuid))
            AND ($7::uuid[] IS NULL OR ct.id = ANY(ARRAY(SELECT c.contact_id {TaggedOfAll} AND t.tag_id = ANY($7::uuid[]))))
            AND ($8::uuid IS NULL OR ct.id = ANY(ARRAY(SELECT c.contact_id {SeenOfAll} AND c.assignee_member_ids @> ARRAY[$8::uuid])))
            AND (NOT $9::boolean OR (SELECT true {Seen} AND cardinality(c.assignee_member_ids) > 0 LIMIT 1) IS NOT TRUE)
            AND ($10::boolean IS NULL OR (ct.phone_digits <> '') = $10::boolean)
            AND ($11::uuid[] IS NULL OR ct.id = ANY(ARRAY(SELECT c.contact_id {SeenOfAll} AND c.channel_account_id = ANY($11::uuid[]))))
            AND ($12::boolean IS NOT TRUE OR EXISTS (SELECT 1 {Won}))
            AND ($12::boolean IS NOT FALSE OR {NeverBought})
            AND ($13::timestamptz IS NULL OR ct.created_at >= $13::timestamptz)
            AND ($14::timestamptz IS NULL OR ct.created_at < $14::timestamptz)
            """;

        // How often and when last every customer with a won deal bought.
        internal const string Bought = $"""
            bought AS MATERIALIZED (
                SELECT contact_id, count(*)::integer AS times, max(closed_at) AS last_at
                FROM omni_deal
                WHERE organization_id = $1 AND outcome = {DealOutcomeWon}
                GROUP BY contact_id)
            """;

        // The buyers who pass the filters, probed in the order the subquery over bought gives. The probe stops when the page
        // is full, where a join would test every buyer before sorting.
        internal const string Probe = $"""
            CROSS JOIN LATERAL (SELECT ct.id FROM omni_contact AS ct WHERE ct.id = b.contact_id AND {Filters} LIMIT 1) AS f
            """;

        // Only the last three digits of a phone leave the database (D17).
        internal const string Rows = $"""
            SELECT ct.id, ct.display_name, right(ct.phone_digits, 3),
                   ARRAY(SELECT DISTINCT a.channel_kind
                         FROM omni_channel_account AS a
                         WHERE a.organization_id = $1 AND a.id IN (SELECT c.channel_account_id {Seen})
                         ORDER BY a.channel_kind),
                   (SELECT d.stage_id FROM omni_deal AS d
                    WHERE d.organization_id = $1 AND d.contact_id = ct.id AND d.outcome = {DealOutcomeOpen}),
                   ARRAY(SELECT DISTINCT t.tag_id {SeenTagged} ORDER BY t.tag_id),
                   ARRAY(SELECT DISTINCT m.member_id
                         FROM (SELECT c.assignee_member_ids {Seen}) AS s, unnest(s.assignee_member_ids) AS m(member_id)
                         ORDER BY m.member_id),
                   (SELECT count(*)::integer {Won}),
                   (SELECT max(w.closed_at) {Won}),
                   ct.last_message_at, ct.created_at,
                   (SELECT c.id {Seen} ORDER BY c.last_message_at DESC NULLS LAST, c.id LIMIT 1)
            FROM page AS p
            JOIN omni_contact AS ct ON ct.organization_id = $1 AND ct.id = p.contact_id
            """;
    }

    // For the transaction the list or count runs in. The planner prices a probe per contact as though every contact were
    // read, far above where it compiles a plan, and compiling then takes many times what the statement itself does.
    internal const string CompileNoPlan = "SELECT set_config('jit', 'off', true);";

    // $15 one more than the most that is counted.
    internal const string Count = $"""
        SELECT count(*)::integer
        FROM (SELECT 1
              FROM omni_contact AS ct
              WHERE {Conditions.Filters}
              LIMIT $15) AS s;
        """;

    // Newest first; contacts without a message are the second segment.
    internal const string ByLastMessage = $"""
        WITH page AS MATERIALIZED (
            SELECT * FROM (
            (SELECT 1 AS segment, ct.id AS contact_id, ct.last_message_at AS order_key
             FROM omni_contact AS ct
             WHERE {Conditions.Filters}
               AND ct.last_message_at IS NOT NULL AND NOT $17::boolean
               AND ($16::uuid IS NULL OR (ct.last_message_at, ct.id) < ($18::timestamptz, $16::uuid))
             ORDER BY ct.last_message_at DESC, ct.id DESC
             LIMIT $15)
            UNION ALL
            (SELECT 2 AS segment, ct.id AS contact_id, NULL::timestamptz AS order_key
             FROM omni_contact AS ct
             WHERE {Conditions.Filters}
               AND ct.last_message_at IS NULL AND (NOT $17::boolean OR ct.id < $16::uuid)
             ORDER BY ct.id DESC
             LIMIT $15)
            ) AS u
            ORDER BY segment, order_key DESC, contact_id DESC
            LIMIT $15
        )
        {Conditions.Rows}
        ORDER BY p.segment, p.order_key DESC, p.contact_id DESC;
        """;

    internal const string ByNameUp = $"""
        WITH page AS MATERIALIZED (
            SELECT * FROM (
            (SELECT 1 AS segment, ct.id AS contact_id, {Conditions.Name} AS order_key
             FROM omni_contact AS ct
             WHERE {Conditions.Filters}
               AND {Conditions.Name} <> '' AND NOT $17::boolean
               AND ($16::uuid IS NULL OR ({Conditions.Name}, ct.id) > ({Conditions.AfterName}, $16::uuid))
             ORDER BY {Conditions.Name}, ct.id
             LIMIT $15)
            UNION ALL
            (SELECT 2 AS segment, ct.id AS contact_id, NULL::text AS order_key
             FROM omni_contact AS ct
             WHERE {Conditions.Filters}
               AND {Conditions.Name} <= '' AND (NOT $17::boolean OR ct.id > $16::uuid)
             ORDER BY {Conditions.Name}, ct.id
             LIMIT $15)
            ) AS u
            ORDER BY segment, order_key, contact_id
            LIMIT $15
        )
        {Conditions.Rows}
        ORDER BY p.segment, p.order_key, p.contact_id;
        """;

    internal const string ByAddedUp = $"""
        WITH page AS MATERIALIZED (
            SELECT * FROM (
            (SELECT 1 AS segment, ct.id AS contact_id, ct.created_at AS order_key
             FROM omni_contact AS ct
             WHERE {Conditions.Filters}
               AND NOT $17::boolean AND ($16::uuid IS NULL OR (ct.created_at, ct.id) > ($18::timestamptz, $16::uuid))
             ORDER BY ct.created_at, ct.id
             LIMIT $15)
            ) AS u
            ORDER BY order_key, contact_id
            LIMIT $15
        )
        {Conditions.Rows}
        ORDER BY p.order_key, p.contact_id;
        """;

    internal const string ByNameDown = $"""
        WITH page AS MATERIALIZED (
            SELECT * FROM (
            (SELECT 1 AS segment, ct.id AS contact_id, {Conditions.Name} AS order_key
             FROM omni_contact AS ct
             WHERE {Conditions.Filters}
               AND {Conditions.Name} <> '' AND NOT $17::boolean
               AND ($16::uuid IS NULL OR ({Conditions.Name}, ct.id) < ({Conditions.AfterName}, $16::uuid))
             ORDER BY {Conditions.Name} DESC, ct.id DESC
             LIMIT $15)
            UNION ALL
            (SELECT 2 AS segment, ct.id AS contact_id, NULL::text AS order_key
             FROM omni_contact AS ct
             WHERE {Conditions.Filters}
               AND {Conditions.Name} <= '' AND (NOT $17::boolean OR ct.id < $16::uuid)
             ORDER BY {Conditions.Name} DESC, ct.id DESC
             LIMIT $15)
            ) AS u
            ORDER BY segment, order_key DESC, contact_id DESC
            LIMIT $15
        )
        {Conditions.Rows}
        ORDER BY p.segment, p.order_key DESC, p.contact_id DESC;
        """;

    internal const string ByAddedDown = $"""
        WITH page AS MATERIALIZED (
            SELECT * FROM (
            (SELECT 1 AS segment, ct.id AS contact_id, ct.created_at AS order_key
             FROM omni_contact AS ct
             WHERE {Conditions.Filters}
               AND NOT $17::boolean AND ($16::uuid IS NULL OR (ct.created_at, ct.id) < ($18::timestamptz, $16::uuid))
             ORDER BY ct.created_at DESC, ct.id DESC
             LIMIT $15)
            ) AS u
            ORDER BY order_key DESC, contact_id DESC
            LIMIT $15
        )
        {Conditions.Rows}
        ORDER BY p.order_key DESC, p.contact_id DESC;
        """;

    internal const string ByLastPurchaseUp = $"""
        WITH {Conditions.Bought}, page AS MATERIALIZED (
            SELECT * FROM (
            (SELECT 1 AS segment, b.contact_id, b.last_at AS order_key
             FROM (SELECT * FROM bought AS b
                   WHERE NOT $17::boolean AND ($16::uuid IS NULL OR (b.last_at, b.contact_id) > ($18::timestamptz, $16::uuid))
                   ORDER BY b.last_at, b.contact_id) AS b
             {Conditions.Probe}
             ORDER BY b.last_at, b.contact_id
             LIMIT $15)
            UNION ALL
            (SELECT 2 AS segment, ct.id AS contact_id, NULL::timestamptz AS order_key
             FROM omni_contact AS ct
             WHERE {Conditions.Filters}
               AND {Conditions.NeverBought} AND (NOT $17::boolean OR ct.id > $16::uuid)
             ORDER BY ct.id
             LIMIT $15)
            ) AS u
            ORDER BY segment, order_key, contact_id
            LIMIT $15
        )
        {Conditions.Rows}
        ORDER BY p.segment, p.order_key, p.contact_id;
        """;

    internal const string ByLastPurchaseDown = $"""
        WITH {Conditions.Bought}, page AS MATERIALIZED (
            SELECT * FROM (
            (SELECT 1 AS segment, b.contact_id, b.last_at AS order_key
             FROM (SELECT * FROM bought AS b
                   WHERE NOT $17::boolean AND ($16::uuid IS NULL OR (b.last_at, b.contact_id) < ($18::timestamptz, $16::uuid))
                   ORDER BY b.last_at DESC, b.contact_id DESC) AS b
             {Conditions.Probe}
             ORDER BY b.last_at DESC, b.contact_id DESC
             LIMIT $15)
            UNION ALL
            (SELECT 2 AS segment, ct.id AS contact_id, NULL::timestamptz AS order_key
             FROM omni_contact AS ct
             WHERE {Conditions.Filters}
               AND {Conditions.NeverBought} AND (NOT $17::boolean OR ct.id < $16::uuid)
             ORDER BY ct.id DESC
             LIMIT $15)
            ) AS u
            ORDER BY segment, order_key DESC, contact_id DESC
            LIMIT $15
        )
        {Conditions.Rows}
        ORDER BY p.segment, p.order_key DESC, p.contact_id DESC;
        """;

    // Zero is a value: smallest first starts with those who never bought, and the second segment is the buyers.
    internal const string ByTimesBoughtUp = $"""
        WITH {Conditions.Bought}, page AS MATERIALIZED (
            SELECT * FROM (
            (SELECT 1 AS segment, ct.id AS contact_id, 0 AS order_key
             FROM omni_contact AS ct
             WHERE {Conditions.Filters}
               AND {Conditions.NeverBought} AND NOT $17::boolean AND ($16::uuid IS NULL OR ct.id > $16::uuid)
             ORDER BY ct.id
             LIMIT $15)
            UNION ALL
            (SELECT 2 AS segment, b.contact_id, b.times AS order_key
             FROM (SELECT * FROM bought AS b
                   WHERE NOT $17::boolean OR (b.times, b.contact_id) > ($18::integer, $16::uuid)
                   ORDER BY b.times, b.contact_id) AS b
             {Conditions.Probe}
             ORDER BY b.times, b.contact_id
             LIMIT $15)
            ) AS u
            ORDER BY segment, order_key, contact_id
            LIMIT $15
        )
        {Conditions.Rows}
        ORDER BY p.segment, p.order_key, p.contact_id;
        """;

    internal const string ByTimesBoughtDown = $"""
        WITH {Conditions.Bought}, page AS MATERIALIZED (
            SELECT * FROM (
            (SELECT 1 AS segment, b.contact_id, b.times AS order_key
             FROM (SELECT * FROM bought AS b
                   WHERE NOT $17::boolean AND ($16::uuid IS NULL OR (b.times, b.contact_id) < ($18::integer, $16::uuid))
                   ORDER BY b.times DESC, b.contact_id DESC) AS b
             {Conditions.Probe}
             ORDER BY b.times DESC, b.contact_id DESC
             LIMIT $15)
            UNION ALL
            (SELECT 2 AS segment, ct.id AS contact_id, 0 AS order_key
             FROM omni_contact AS ct
             WHERE {Conditions.Filters}
               AND {Conditions.NeverBought} AND (NOT $17::boolean OR ct.id < $16::uuid)
             ORDER BY ct.id DESC
             LIMIT $15)
            ) AS u
            ORDER BY segment, order_key DESC, contact_id DESC
            LIMIT $15
        )
        {Conditions.Rows}
        ORDER BY p.segment, p.order_key DESC, p.contact_id DESC;
        """;
}
