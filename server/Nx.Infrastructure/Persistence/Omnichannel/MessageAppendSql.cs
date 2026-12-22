// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>Hand-written PostgreSQL statements for what the inbound and outbound message stores both run after they append a message.</summary>
internal static class MessageAppendSql
{
    // $5 = customer inbound, $7 = answered by an agent or from the phone (clears waiting). Notes pass false for both.
    // A resolved conversation reopened by the customer remembers its agents and, under automatic distribution,
    // becomes unassigned so the routing worker can hand it back (returning customers stay with their agent).
    // A non-open conversation (pending or resolved, rows that predate the removal of the support-status control)
    // is reopened by the customer; only a resolved one is unassigned for redistribution.
    internal const string UpdateConversationAfterMessage = $$"""
        UPDATE omni_conversation
        SET last_seq = $3,
            last_message_at = GREATEST(COALESCE(last_message_at, $4), $4),
            last_inbound_at = CASE WHEN $5 THEN GREATEST(COALESCE(last_inbound_at, $4), $4) ELSE last_inbound_at END,
            waiting_since = CASE
                WHEN $5 THEN COALESCE(waiting_since, $4)
                WHEN $7 THEN NULL
                ELSE waiting_since END,
            last_outbound_at = CASE WHEN $7 THEN $4 ELSE last_outbound_at END,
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
            escalation_count = CASE WHEN $5 AND state = {{ConversationStateResolved}} THEN 0 ELSE escalation_count END,
            state = CASE WHEN $5 AND state <> {{ConversationStateOpen}} THEN {{ConversationStateOpen}} ELSE state END,
            updated_at = $6
        WHERE organization_id = $1 AND id = $2;
        """;
}
