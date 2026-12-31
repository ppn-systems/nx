// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Inbox;

/// <summary>
/// The filtered inbox. A page is chosen first and only its rows are then read in full, as in
/// <c>ConversationSql.ListConversationsForMember</c>. Every statement is scoped by <c>organization_id</c>.
/// </summary>
internal static class InboxFilterSql
{
    // The nested type keeps these fragments away from SqlTenantIsolationGuardTests, which reads every string const of a *Sql
    // type as a whole statement. Each reads omni_conversation aliased c, with the member in $2.
    private static class Conditions
    {
        // Who waits for a reply is what the care report counts: a single customer whose wait has not ended.
        internal const string Waiting = $"c.waiting_since IS NOT NULL AND c.kind = {ChannelConversationKindDirect}";

        // The rule of the row's unread count, plus the mark an agent set by hand; reads the joins of From. It is in two
        // halves, so that Count can look into the messages of only as many conversations as it counts. No message is past
        // last_seq, so the first half drops every conversation read to its end without a look into its messages.
        internal const string UnreadCandidate =
            "(COALESCE(mk.manual_unread, false) OR c.last_seq > COALESCE(r.last_read_seq, 0))";

        internal const string UnreadConfirmed = $"""
            (COALESCE(mk.manual_unread, false)
             OR EXISTS (SELECT 1
                        FROM omni_message AS um
                        WHERE um.organization_id = c.organization_id AND um.conversation_id = c.id
                          AND um.direction = {MessageDirectionInbound}
                          AND um.seq > COALESCE(r.last_read_seq, 0)))
            """;

        internal const string Unread = $"({UnreadCandidate} AND {UnreadConfirmed})";

        // $3 apply visibility, $5 unread, $6 has phone, $7 assignee, $8 nobody, $9 tags, $10 accounts, $11 from, $12 to,
        // $13 step. A parameter that is NULL or false leaves its condition out of the plan.
        internal const string Filters = $"""
            (NOT $3::boolean OR {ConversationVisibilitySqlColumns.VisibleToMember})
            AND (NOT $5::boolean OR {Unread})
            AND ($6::boolean IS NULL OR (c.kind = {ChannelConversationKindDirect} AND $6::boolean = EXISTS (
                    SELECT 1
                    FROM omni_contact AS p
                    WHERE p.organization_id = c.organization_id AND p.id = c.contact_id AND p.phone <> '')))
            AND ($7::uuid IS NULL OR c.assignee_member_ids @> ARRAY[$7::uuid])
            AND (NOT $8::boolean OR cardinality(c.assignee_member_ids) = 0)
            AND ($9::uuid[] IS NULL OR c.id IN (
                    SELECT t.conversation_id
                    FROM omni_conversation_tag AS t
                    WHERE t.organization_id = $1 AND t.tag_id = ANY($9::uuid[])))
            AND ($10::uuid[] IS NULL OR c.channel_account_id = ANY($10::uuid[]))
            AND ($11::timestamptz IS NULL OR c.last_message_at >= $11::timestamptz)
            AND ($12::timestamptz IS NULL OR c.last_message_at < $12::timestamptz)
            AND ($13::uuid IS NULL OR c.contact_id IN (
                    SELECT d.contact_id
                    FROM omni_deal AS d
                    WHERE d.organization_id = $1 AND d.outcome = {DealOutcomeOpen} AND d.stage_id = $13::uuid))
            """;

        // The joins on a whole primary key; the planner leaves them out of a statement that does not ask for unread.
        internal const string From = $"""
            FROM omni_conversation AS c
            {ConversationVisibilitySqlColumns.RoutingJoin}
            {ConversationSummarySqlColumns.ReadJoin}
            LEFT JOIN omni_conversation_marker AS mk
              ON mk.organization_id = c.organization_id AND mk.conversation_id = c.id
            """;

        // A conversation that holds only friend request cards is no conversation waiting for an agent yet.
        internal const string SomebodyWrote = """
            (c.last_seq = 0 OR c.last_seq > (SELECT count(*) FROM omni_friend_invite AS i
                                             WHERE i.organization_id = c.organization_id AND i.conversation_id = c.id))
            """;

        // $3 apply visibility, $4 accounts: what Count counts among.
        internal const string Countable = $"""
            c.organization_id = $1
            AND (NOT $3::boolean OR {ConversationVisibilitySqlColumns.VisibleToMember})
            AND ($4::uuid[] IS NULL OR c.channel_account_id = ANY($4::uuid[]))
            """;

        internal const string Columns = $"""
            SELECT {ConversationSummarySqlColumns.Head}
            {ConversationSummarySqlColumns.MemberReadState}
            {ConversationSummarySqlColumns.Tail}
            """;

        internal const string Joins = $"""
            {ConversationSummarySqlColumns.Joins}
            {ConversationSummarySqlColumns.ReadJoin}
            """;
    }

    // $4 limit. $14 the time of the last row read ('infinity' on the first page), $15 its id. Conversations without a
    // message come last, by id: $16 says the last row read was one of them, $17 is its id (empty before). Two branches, so
    // that each walks ix_omni_conversation_inbox from where the page starts instead of from the newest row.
    internal const string ListNewest = $"""
        {Conditions.Columns}
        FROM (
            (SELECT c.*
             {Conditions.From}
             WHERE c.organization_id = $1
               AND NOT $16::boolean
               AND c.last_message_at <= $14::timestamptz
               AND (c.last_message_at < $14::timestamptz OR c.id > $15::uuid)
               AND {Conditions.Filters}
             ORDER BY c.last_message_at DESC NULLS LAST, c.id
             LIMIT $4)
            UNION ALL
            (SELECT c.*
             {Conditions.From}
             WHERE c.organization_id = $1
               AND c.last_message_at IS NULL
               AND c.id > $17::uuid
               AND {Conditions.Filters}
             ORDER BY c.last_message_at DESC NULLS LAST, c.id
             LIMIT $4)
            ORDER BY last_message_at DESC NULLS LAST, id
            LIMIT $4
        ) AS c
        {Conditions.Joins}
        ORDER BY c.last_message_at DESC NULLS LAST, c.id;
        """;

    // $4 limit, $14 and $15 the wait and id of the last row read ('-infinity' on the first page), along
    // ix_omni_conversation_waiting_keyset.
    internal const string ListWaiting = $"""
        {Conditions.Columns}
        FROM (
            SELECT c.*
            {Conditions.From}
            WHERE c.organization_id = $1
              AND {Conditions.Waiting}
              AND (c.waiting_since, c.id) > ($14::timestamptz, $15::uuid)
              AND {Conditions.Filters}
            ORDER BY c.waiting_since, c.id
            LIMIT $4
        ) AS c
        {Conditions.Joins}
        ORDER BY c.waiting_since, c.id;
        """;

    // $3 apply visibility, $4 accounts. Each figure is at most 100, because a badge shows "99+" above 99. Unread first
    // reads the candidates in one scan: without a LIMIT there, the member's read rows are hashed once instead of looked up
    // one conversation at a time. Only then does it look into messages, until 100 are unread. The candidates take the names
    // c, r and mk again, so that UnreadConfirmed reads them as it reads the tables.
    internal const string Count = $"""
        SELECT (SELECT count(*)::int
                FROM (SELECT 1
                      {Conditions.From}
                      WHERE {Conditions.Countable} AND {Conditions.Waiting}
                      LIMIT 100) AS w),
               (SELECT count(*)::int
                FROM (WITH candidate AS MATERIALIZED (
                          SELECT c.organization_id, c.id, r.last_read_seq, mk.manual_unread
                          {Conditions.From}
                          WHERE {Conditions.Countable} AND {Conditions.UnreadCandidate})
                      SELECT 1
                      FROM candidate AS c
                      CROSS JOIN LATERAL (SELECT c.last_read_seq) AS r
                      CROSS JOIN LATERAL (SELECT c.manual_unread) AS mk
                      WHERE {Conditions.UnreadConfirmed}
                      LIMIT 100) AS u),
               (SELECT count(*)::int
                FROM (SELECT 1
                      {Conditions.From}
                      WHERE {Conditions.Countable} AND cardinality(c.assignee_member_ids) = 0
                        AND {Conditions.SomebodyWrote}
                      LIMIT 100) AS n);
        """;
}
