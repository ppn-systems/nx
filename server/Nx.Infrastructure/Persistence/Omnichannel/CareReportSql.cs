// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// Hand-written PostgreSQL statements for the customer-care figures. Every statement is scoped by <c>organization_id</c>, counts single
/// customers only, never a conversation that holds nothing but friend request cards, and none reads <c>omni_message</c>: messages and replies are counted when they happen, into <c>omni_care_count</c>.
/// In the period statements $2 is the channel account (or null), $3 and $4 the period and $5 the viewer's offset in seconds.
/// </summary>
internal static class CareReportSql
{
    internal const string Now = $"""
        SELECT (COUNT(*) FILTER (WHERE state = {ConversationStateOpen}))::int,
               (COUNT(*) FILTER (WHERE state = {ConversationStateOpen} AND cardinality(assignee_member_ids) = 0))::int,
               (COUNT(*) FILTER (WHERE waiting_since IS NOT NULL))::int,
               MIN(waiting_since)
        FROM omni_conversation AS c
        WHERE c.organization_id = $1 AND c.kind = {ChannelConversationKindDirect}
          AND ($2::uuid IS NULL OR channel_account_id = $2::uuid)
          AND (c.last_seq = 0 OR c.last_seq > (SELECT COUNT(*) FROM omni_friend_invite AS i
                                              WHERE i.organization_id = c.organization_id AND i.conversation_id = c.id));
        """;

    internal const string NewConversationsPerDay = $"""
        SELECT floor((extract(epoch FROM created_at) + $5::int) / 86400)::bigint AS day, COUNT(*)::int
        FROM omni_conversation AS c
        WHERE c.organization_id = $1 AND c.kind = {ChannelConversationKindDirect}
          AND ($2::uuid IS NULL OR channel_account_id = $2::uuid)
          AND created_at >= $3 AND created_at < $4
          AND (c.last_seq = 0 OR c.last_seq > (SELECT COUNT(*) FROM omni_friend_invite AS i
                                              WHERE i.organization_id = c.organization_id AND i.conversation_id = c.id))
        GROUP BY 1;
        """;

    internal const string MessageCountsPerDay = """
        SELECT floor((extract(epoch FROM bucket_at) + $5::int) / 86400)::bigint AS day,
               SUM(customer_messages)::int, SUM(replies)::int
        FROM omni_care_count
        WHERE organization_id = $1
          AND ($2::uuid IS NULL OR channel_account_id = $2::uuid)
          AND bucket_at >= $3 AND bucket_at < $4
        GROUP BY 1;
        """;

    // A wait belongs to the day it was answered. The row with a null day is the whole period.
    internal const string WaitsPerDay = """
        SELECT w.day,
               COUNT(w.ms)::int,
               COALESCE(round(percentile_cont(0.5) WITHIN GROUP (ORDER BY w.ms)), 0)::bigint,
               COALESCE(round(percentile_cont(0.9) WITHIN GROUP (ORDER BY w.ms)), 0)::bigint,
               (COUNT(*) FILTER (WHERE w.ms <= 300000))::int,
               (COUNT(*) FILTER (WHERE w.ms <= 900000))::int,
               (COUNT(*) FILTER (WHERE w.ms <= 3600000))::int
        FROM (SELECT floor((extract(epoch FROM ended_at) + $5::int) / 86400)::bigint AS day,
                     (extract(epoch FROM (ended_at - started_at)) * 1000)::float8 AS ms
              FROM omni_answered_wait
              WHERE organization_id = $1
                AND ($2::uuid IS NULL OR channel_account_id = $2::uuid)
                AND ended_at >= $3 AND ended_at < $4) AS w
        GROUP BY GROUPING SETS ((w.day), ());
        """;

    // $5 = limit. Replies from the phone and customer messages carry the empty member id and belong to nobody.
    internal const string Members = $"""
        WITH replied AS (
            SELECT member_id, SUM(replies)::int AS replies
            FROM omni_care_count
            WHERE organization_id = $1
              AND ($2::uuid IS NULL OR channel_account_id = $2::uuid)
              AND bucket_at >= $3 AND bucket_at < $4
              AND replies > 0 AND member_id <> '00000000-0000-0000-0000-000000000000'
            GROUP BY member_id),
        waited AS (
            SELECT member_id, COUNT(*)::int AS waits,
                   round(percentile_cont(0.5) WITHIN GROUP (ORDER BY (extract(epoch FROM (ended_at - started_at)) * 1000)::float8))::bigint AS median_ms
            FROM omni_answered_wait
            WHERE organization_id = $1
              AND ($2::uuid IS NULL OR channel_account_id = $2::uuid)
              AND ended_at >= $3 AND ended_at < $4
              AND member_id IS NOT NULL
            GROUP BY member_id),
        assigned AS (
            SELECT a.member_id, COUNT(*)::int AS conversations
            FROM omni_conversation AS c
            CROSS JOIN LATERAL unnest(c.assignee_member_ids) AS a(member_id)
            WHERE c.organization_id = $1 AND c.kind = {ChannelConversationKindDirect} AND c.state = {ConversationStateOpen}
              AND ($2::uuid IS NULL OR c.channel_account_id = $2::uuid)
            GROUP BY a.member_id),
        ids AS (
            SELECT member_id FROM replied
            UNION SELECT member_id FROM waited
            UNION SELECT member_id FROM assigned)
        SELECT i.member_id,
               CASE WHEN m.erased_at IS NULL THEN m.display_name ELSE '' END,
               m.erased_at IS NOT NULL,
               COALESCE(r.replies, 0),
               COALESCE(w.waits, 0),
               COALESCE(w.median_ms, 0),
               COALESCE(a.conversations, 0)
        FROM ids AS i
        JOIN member AS m ON m.organization_id = $1 AND m.id = i.member_id
        LEFT JOIN replied AS r ON r.member_id = i.member_id
        LEFT JOIN waited AS w ON w.member_id = i.member_id
        LEFT JOIN assigned AS a ON a.member_id = i.member_id
        ORDER BY COALESCE(r.replies, 0) DESC, COALESCE(w.waits, 0) DESC, COALESCE(a.conversations, 0) DESC, i.member_id
        LIMIT $5;
        """;
}
