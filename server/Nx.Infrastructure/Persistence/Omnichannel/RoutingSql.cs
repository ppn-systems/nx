// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// Hand-written PostgreSQL statements for omnichannel routing. Every statement is scoped by <c>organization_id</c>
/// (forced RLS backs this up) and none is allowlisted as global.
/// </summary>
internal static class RoutingSql
{
    internal const string GetSettings = """
        SELECT channel_account_id, mode, online_policy, visibility, shuffle_each_cycle, auto_assign_first_replier,
               max_unreplied_per_agent, keep_returning_customer_agent, escalate_unread_after_minutes,
               escalation_max_extra_agents, use_working_hours, utc_offset_minutes, working_days::text,
               off_hours_policy, version
        FROM omni_routing_settings
        WHERE organization_id = $1 AND channel_account_id = $2;
        """;

    internal const string ChannelAccountExists = """
        SELECT 1
        FROM omni_channel_account
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string UpsertSettings = """
        INSERT INTO omni_routing_settings (
            organization_id, channel_account_id, mode, online_policy, visibility, shuffle_each_cycle,
            auto_assign_first_replier, max_unreplied_per_agent, keep_returning_customer_agent,
            escalate_unread_after_minutes, escalation_max_extra_agents, use_working_hours, utc_offset_minutes,
            working_days, off_hours_policy, version, updated_at, updated_by)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14::jsonb, $15, 1, $16, $17)
        ON CONFLICT (organization_id, channel_account_id) DO UPDATE
            SET mode = EXCLUDED.mode,
                online_policy = EXCLUDED.online_policy,
                visibility = EXCLUDED.visibility,
                shuffle_each_cycle = EXCLUDED.shuffle_each_cycle,
                auto_assign_first_replier = EXCLUDED.auto_assign_first_replier,
                max_unreplied_per_agent = EXCLUDED.max_unreplied_per_agent,
                keep_returning_customer_agent = EXCLUDED.keep_returning_customer_agent,
                escalate_unread_after_minutes = EXCLUDED.escalate_unread_after_minutes,
                escalation_max_extra_agents = EXCLUDED.escalation_max_extra_agents,
                use_working_hours = EXCLUDED.use_working_hours,
                utc_offset_minutes = EXCLUDED.utc_offset_minutes,
                working_days = EXCLUDED.working_days,
                off_hours_policy = EXCLUDED.off_hours_policy,
                version = omni_routing_settings.version + 1,
                updated_at = EXCLUDED.updated_at,
                updated_by = EXCLUDED.updated_by
        RETURNING version;
        """;

    internal const string GetAgents = """
        SELECT member_id, weight, sort_order, last_assigned_at
        FROM omni_routing_agent
        WHERE organization_id = $1 AND channel_account_id = $2
        ORDER BY sort_order, member_id;
        """;

    internal const string ListPoolMemberIds = """
        SELECT DISTINCT member_id
        FROM omni_routing_agent
        WHERE organization_id = $1 AND channel_account_id = ANY($2::uuid[])
        ORDER BY member_id;
        """;

    internal const string DeleteRemovedAgents = """
        DELETE FROM omni_routing_agent
        WHERE organization_id = $1 AND channel_account_id = $2 AND NOT (member_id = ANY($3::uuid[]));
        """;

    internal const string DeleteRemovedCycleSlots = """
        DELETE FROM omni_routing_cycle
        WHERE organization_id = $1 AND channel_account_id = $2 AND NOT (member_id = ANY($3::uuid[]));
        """;

    internal const string UpsertAgent = """
        INSERT INTO omni_routing_agent (organization_id, channel_account_id, member_id, weight, sort_order)
        VALUES ($1, $2, $3, $4, $5)
        ON CONFLICT (organization_id, channel_account_id, member_id) DO UPDATE
            SET weight = EXCLUDED.weight, sort_order = EXCLUDED.sort_order;
        """;

    internal const string DeleteCycle = """
        DELETE FROM omni_routing_cycle
        WHERE organization_id = $1 AND channel_account_id = $2;
        """;

    internal const string GetCycle = """
        SELECT member_id, position, remaining
        FROM omni_routing_cycle
        WHERE organization_id = $1 AND channel_account_id = $2
        ORDER BY position, member_id;
        """;

    internal const string InsertCycleSlots = """
        INSERT INTO omni_routing_cycle (organization_id, channel_account_id, member_id, position, remaining)
        SELECT $1::uuid, $2::uuid, s.member_id, s.position, s.remaining
        FROM unnest($3::uuid[], $4::int[], $5::int[]) AS s(member_id, position, remaining);
        """;

    internal const string ConsumeCycleSlot = """
        UPDATE omni_routing_cycle
        SET remaining = remaining - 1
        WHERE organization_id = $1 AND channel_account_id = $2 AND member_id = $3 AND remaining > 0;
        """;

    internal const string GetAvailability = """
        SELECT availability
        FROM omni_agent_status
        WHERE organization_id = $1 AND member_id = $2;
        """;

    // 'available' is the column default, so this changes nothing anyone reads; it only gives LockAvailability a row.
    internal const string InsertDefaultAvailability = """
        INSERT INTO omni_agent_status (organization_id, member_id, updated_at, updated_by)
        VALUES ($1, $2, $3, $4)
        ON CONFLICT (organization_id, member_id) DO NOTHING;
        """;

    internal const string LockAvailability = """
        SELECT availability
        FROM omni_agent_status
        WHERE organization_id = $1 AND member_id = $2
        FOR UPDATE;
        """;

    internal const string UpsertAvailability = """
        INSERT INTO omni_agent_status (organization_id, member_id, availability, updated_at, updated_by)
        VALUES ($1, $2, $3, $4, $5)
        ON CONFLICT (organization_id, member_id) DO UPDATE
            SET availability = EXCLUDED.availability,
                updated_at = EXCLUDED.updated_at,
                updated_by = EXCLUDED.updated_by;
        """;

    internal const string ListAvailability = """
        SELECT member_id, availability
        FROM omni_agent_status
        WHERE organization_id = $1
        ORDER BY member_id;
        """;

    // Unreplied = waiting_since IS NOT NULL (the latest customer message is not answered yet), whatever the state.
    // Single customers only: a group waits after any member writes. The kind stays in ON so an agent with none keeps a row.
    internal const string GetLoads = $"""
        SELECT m.member_id,
               (COUNT(c.id) FILTER (WHERE c.waiting_since IS NOT NULL))::int
        FROM unnest($2::uuid[]) AS m(member_id)
        LEFT JOIN omni_conversation AS c
          ON c.organization_id = $1 AND c.assignee_member_ids @> ARRAY[m.member_id] AND c.kind = {ChannelConversationKindDirect}
        GROUP BY m.member_id;
        """;

    // The advisory key is derived from the organization and the channel account, so one inbox is serialized on one node.
    // organization_id is part of the key: two organizations can never block each other.
    internal const string AdvisoryLock = """
        SELECT pg_advisory_xact_lock(hashtextextended('omni-route:' || $1::text || ':' || $2::text, 0));
        """;

    internal const string GetConversationAccount = """
        SELECT channel_account_id
        FROM omni_conversation
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string LockConversationForRouting = """
        SELECT state, assignee_member_ids
        FROM omni_conversation
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    internal const string AssignConversation = $"""
        UPDATE omni_conversation
        SET assignee_member_ids = ARRAY[$3]::uuid[],
            previous_assignee_member_ids = ARRAY[$3]::uuid[],
            escalation_count = 0,
            updated_at = $4
        WHERE organization_id = $1 AND id = $2 AND state = {ConversationStateOpen} AND kind = {ChannelConversationKindDirect} AND cardinality(assignee_member_ids) = 0;
        """;

    internal const string AddEscalationAssignee = $"""
        UPDATE omni_conversation
        SET assignee_member_ids = assignee_member_ids || ARRAY[$3]::uuid[],
            escalation_count = escalation_count + 1,
            last_escalated_at = $4,
            updated_at = $4
        WHERE organization_id = $1 AND id = $2 AND state = {ConversationStateOpen} AND cardinality(assignee_member_ids) > 0
          AND NOT (assignee_member_ids @> ARRAY[$3]::uuid[]);
        """;

    internal const string TouchAgentAssigned = """
        UPDATE omni_routing_agent
        SET last_assigned_at = $4
        WHERE organization_id = $1 AND channel_account_id = $2 AND member_id = $3;
        """;

    internal const string ListQueuedConversations = $"""
        SELECT id, channel_account_id, waiting_since
        FROM omni_conversation
        WHERE organization_id = $1
          AND channel_account_id = $2
          AND state = {ConversationStateOpen}
          AND kind = {ChannelConversationKindDirect}
          AND cardinality(assignee_member_ids) = 0
          AND waiting_since IS NOT NULL
        ORDER BY waiting_since, id
        LIMIT $3;
        """;

    internal const string ListAutoRoutedAccounts = $"""
        SELECT channel_account_id
        FROM omni_routing_settings
        WHERE organization_id = $1 AND mode IN ({RoutingModeRoundRobin}, {RoutingModeLoadBalanced})
        ORDER BY channel_account_id;
        """;

    internal const string ListEscalationCandidates = $"""
        SELECT c.id, c.channel_account_id, c.escalation_count::int, c.assignee_member_ids
        FROM omni_conversation AS c
        JOIN omni_routing_settings AS s
          ON s.organization_id = c.organization_id AND s.channel_account_id = c.channel_account_id
        WHERE c.organization_id = $1
          AND s.escalate_unread_after_minutes > 0
          AND c.state = {ConversationStateOpen}
          AND c.kind = {ChannelConversationKindDirect}
          AND cardinality(c.assignee_member_ids) > 0
          AND c.waiting_since IS NOT NULL
          AND c.escalation_count < s.escalation_max_extra_agents
          AND GREATEST(c.waiting_since, COALESCE(c.last_escalated_at, c.waiting_since))
              <= $2 - make_interval(mins => s.escalate_unread_after_minutes)
          AND NOT EXISTS (
              SELECT 1
              FROM omni_conversation_read AS r
              WHERE r.organization_id = c.organization_id
                AND r.conversation_id = c.id
                AND r.member_id = ANY(c.assignee_member_ids)
                AND r.last_read_seq >= COALESCE((
                    SELECT MAX(m.seq)
                    FROM omni_message AS m
                    WHERE m.organization_id = c.organization_id AND m.conversation_id = c.id AND m.direction = {MessageDirectionInbound}), 0))
        ORDER BY c.waiting_since, c.id
        LIMIT $3;
        """;
}
