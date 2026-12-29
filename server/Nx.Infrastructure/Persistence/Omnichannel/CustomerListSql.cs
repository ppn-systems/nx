// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// The customers in care. Every statement is scoped by <c>organization_id</c>, and who sees a contact is part of it, so a
/// page is full when enough visible customers exist and a count tells of no other.
/// </summary>
internal static class CustomerListSql
{
    // Everyone with something open: at most one open deal and at most one open follow-up each, so a contact appears once.
    // Materialized so the contact joins on one column: joined straight on the full join, the planner expects almost no row
    // without a follow-up and scans every contact once per customer.
    private const string Care = $"""
        WITH care AS MATERIALIZED (
            SELECT COALESCE(d.contact_id, f.contact_id) AS contact_id, d.deal_id, d.stage_id, d.amount, d.changed_at,
                   f.follow_up_id, f.conversation_id, f.member_id, f.due_at
            FROM (SELECT id AS deal_id, contact_id, stage_id, amount, changed_at
                  FROM omni_deal
                  WHERE organization_id = $1 AND outcome = {DealOutcomeOpen}) AS d
            FULL JOIN (SELECT id AS follow_up_id, contact_id, conversation_id, member_id, due_at
                       FROM omni_follow_up
                       WHERE organization_id = $1 AND done_at IS NULL AND cancelled_at IS NULL) AS f
              ON f.contact_id = d.contact_id
        )
        """;

    // $2 member, $3 apply visibility, $4 only the member's own.
    private const string InCare = $"""
        FROM care AS k
        JOIN omni_contact AS ct
          ON ct.organization_id = $1 AND ct.id = k.contact_id AND ct.merged_into_id IS NULL AND ct.erased_at IS NULL
        WHERE (NOT $3::boolean OR EXISTS (
                  SELECT 1
                  FROM omni_conversation AS c
                  {ConversationVisibilitySqlColumns.RoutingJoin}
                  WHERE c.organization_id = $1 AND c.contact_id = ct.id AND {ConversationVisibilitySqlColumns.VisibleToMember}))
          AND (NOT $4::boolean OR k.member_id = $2::uuid OR EXISTS (
                  SELECT 1
                  FROM omni_conversation AS m
                  WHERE m.organization_id = $1 AND m.contact_id = ct.id AND m.assignee_member_ids @> ARRAY[$2::uuid]))
        """;

    // $2-$4 as InCare, $5 step (NULL = any), $6 filter, $7 now, $8 end of day, $9 to $11 the last row of the previous
    // page ($9 contact, NULL = from the start; $10 it had no follow-up; $11 its time), $12 limit. The order key is cut to
    // whole milliseconds, which is all a client can send back. The conversation, deal and follow-up of a row are read for the
    // rows of the page only.
    internal const string List = $"""
        {Care}
        SELECT p.contact_id, p.display_name, v.id, v.assignee_member_ids, v.last_message_at, a.channel_kind, od.*, fu.*
        FROM (
            SELECT ct.id AS contact_id, ct.display_name, k.deal_id, k.follow_up_id, k.conversation_id AS follow_up_conversation_id,
                   k.follow_up_id IS NULL AS without_follow_up,
                   date_trunc('milliseconds', COALESCE(k.due_at, k.changed_at)) AS order_at
            {InCare}
              AND ($5::uuid IS NULL OR k.stage_id = $5::uuid)
              AND ($6::smallint = {CustomerListFilterAll}
                   OR ($6::smallint = {CustomerListFilterOverdue} AND k.due_at < $7::timestamptz)
                   OR ($6::smallint = {CustomerListFilterToday} AND k.due_at >= $7::timestamptz AND k.due_at <= $8::timestamptz)
                   OR ($6::smallint = {CustomerListFilterWithoutFollowUp} AND k.follow_up_id IS NULL))
              AND ($9::uuid IS NULL
                   OR (k.follow_up_id IS NULL, date_trunc('milliseconds', COALESCE(k.due_at, k.changed_at)), ct.id)
                      > ($10::boolean, $11::timestamptz, $9::uuid))
            ORDER BY without_follow_up, order_at, contact_id
            LIMIT $12
        ) AS p
        LEFT JOIN LATERAL (
            SELECT c.id, c.channel_account_id, c.assignee_member_ids, c.last_message_at
            FROM omni_conversation AS c
            {ConversationVisibilitySqlColumns.RoutingJoin}
            WHERE c.organization_id = $1 AND c.contact_id = p.contact_id
              AND (NOT $3::boolean OR {ConversationVisibilitySqlColumns.VisibleToMember})
              AND (c.id = p.follow_up_conversation_id OR c.kind = {ChannelConversationKindDirect})
            ORDER BY (c.id = p.follow_up_conversation_id) DESC NULLS LAST, c.last_message_at DESC NULLS LAST, c.id
            LIMIT 1
        ) AS v ON true
        LEFT JOIN omni_channel_account AS a
          ON a.organization_id = $1 AND a.id = v.channel_account_id
        LEFT JOIN LATERAL (
            SELECT {DealSqlColumns.Deal}
            FROM omni_deal
            WHERE organization_id = $1 AND id = p.deal_id
        ) AS od ON true
        LEFT JOIN LATERAL (
            SELECT {FollowUpSqlColumns.FollowUp}
            FROM omni_follow_up
            WHERE organization_id = $1 AND id = p.follow_up_id
        ) AS fu ON true
        ORDER BY p.without_follow_up, p.order_at, p.contact_id;
        """;

    // $2-$4 as InCare, $5 now, $6 end of day. One row over everything (first column 1) and one per step (first column 0);
    // the step row of the customers without an open deal has no step.
    internal const string Count = $"""
        {Care}
        SELECT GROUPING(s.stage_id), s.stage_id,
               count(*)::int,
               (count(*) FILTER (WHERE s.due_at < $5::timestamptz))::int,
               (count(*) FILTER (WHERE s.due_at >= $5::timestamptz AND s.due_at <= $6::timestamptz))::int,
               (count(*) FILTER (WHERE s.follow_up_id IS NULL))::int,
               COALESCE(sum(s.amount), 0)::bigint
        FROM (
            SELECT k.stage_id, k.amount, k.follow_up_id, k.due_at
            {InCare}
        ) AS s
        GROUP BY GROUPING SETS ((), (s.stage_id));
        """;
}
