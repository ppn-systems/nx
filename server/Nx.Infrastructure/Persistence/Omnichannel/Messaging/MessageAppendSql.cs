// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Messaging;

/// <summary>Hand-written PostgreSQL statements for what the inbound and outbound message stores both run after they append a message.</summary>
internal static class MessageAppendSql
{
    // Run under the conversation lock, before the update below: the update's trigger writes the contact, which every writer
    // locks after its conversations and before any counter row.
    internal const string LockConversationContact = """
        SELECT 1
        FROM omni_contact
        WHERE organization_id = $1
          AND id = (SELECT contact_id FROM omni_conversation WHERE organization_id = $1 AND id = $2)
        FOR NO KEY UPDATE;
        """;

    // Returns the assignees as they are after it, so that the caller, who holds the row lock, can tell which it cleared.
    // $5 = customer inbound, $7 = answered by an agent or from the phone (clears waiting). Notes pass false for both.
    // A resolved conversation reopened by the customer remembers its agents and, under automatic distribution,
    // becomes unassigned so the routing worker can hand it back (returning customers stay with their agent).
    // A non-open conversation (pending or resolved, rows that predate the removal of the support-status control)
    // is reopened by the customer; only a resolved one is unassigned for redistribution.
    // The customer-care figures are written by the same statement, so they cost no round trip. Every part of it sees the row as it was
    // before the update (the caller holds its lock), so exactly the message that clears waiting_since records the ended wait, with
    // $8 = its id and $9 = its author (null for a customer and for a reply from the phone). Groups are not counted.
    // Messages can be applied late. A reply from the phone older than the wait neither records nor ends it, and a wait that started
    // before the last reply (a customer message delivered after its answer) is not recorded. A reply written in Nx is always newer.
    internal const string UpdateConversationAfterMessage = $$"""
        WITH ended_wait AS (
            INSERT INTO omni_answered_wait (
                organization_id, reply_message_id, conversation_id, channel_account_id, member_id, started_at, ended_at)
            SELECT organization_id, $8::uuid, id, channel_account_id, $9::uuid, waiting_since, GREATEST($4, waiting_since)
            FROM omni_conversation
            WHERE organization_id = $1 AND id = $2 AND $7::boolean AND waiting_since IS NOT NULL AND kind = {{ChannelConversationKindDirect}}
              AND ($9::uuid IS NOT NULL OR $4 >= waiting_since)
              AND (last_outbound_at IS NULL OR waiting_since >= last_outbound_at)
        ),
        counted AS (
            INSERT INTO omni_care_count AS t (organization_id, bucket_at, channel_account_id, member_id, customer_messages, replies)
            SELECT organization_id, to_timestamp(floor(extract(epoch FROM $4::timestamptz) / 900) * 900), channel_account_id,
                   COALESCE($9::uuid, '00000000-0000-0000-0000-000000000000'), $5::boolean::int, $7::boolean::int
            FROM omni_conversation
            WHERE organization_id = $1 AND id = $2 AND ($5::boolean OR $7::boolean) AND kind = {{ChannelConversationKindDirect}}
            ON CONFLICT (organization_id, bucket_at, channel_account_id, member_id) DO UPDATE
                SET customer_messages = t.customer_messages + EXCLUDED.customer_messages,
                    replies = t.replies + EXCLUDED.replies
        )
        UPDATE omni_conversation
        SET last_seq = $3,
            last_message_at = GREATEST(COALESCE(last_message_at, $4), $4),
            last_inbound_at = CASE WHEN $5 THEN GREATEST(COALESCE(last_inbound_at, $4), $4) ELSE last_inbound_at END,
            waiting_since = CASE
                WHEN $5 THEN COALESCE(waiting_since, $4)
                WHEN $7 AND ($9::uuid IS NOT NULL OR $4 >= waiting_since) THEN NULL
                ELSE waiting_since END,
            last_outbound_at = CASE WHEN $7 THEN GREATEST(COALESCE(last_outbound_at, $4), $4) ELSE last_outbound_at END,
            previous_assignee_member_ids = CASE
                WHEN $5 AND state = {{ConversationStateResolved}} AND cardinality(assignee_member_ids) > 0 THEN assignee_member_ids
                ELSE previous_assignee_member_ids END,
            assignee_member_ids = CASE
                WHEN $5 AND state = {{ConversationStateResolved}} AND EXISTS (
                    SELECT 1
                    FROM omni_routing_settings AS rs
                    WHERE rs.organization_id = $1
                      AND rs.channel_account_id = omni_conversation.channel_account_id
                      AND rs.mode IN ({{RoutingModeRoundRobin}}, {{RoutingModeLoadBalanced}}))
                THEN '{}'::uuid[]
                ELSE assignee_member_ids END,
            state = CASE WHEN $5 AND state <> {{ConversationStateOpen}} THEN {{ConversationStateOpen}} ELSE state END,
            updated_at = $6
        WHERE organization_id = $1 AND id = $2
        RETURNING assignee_member_ids;
        """;
}
