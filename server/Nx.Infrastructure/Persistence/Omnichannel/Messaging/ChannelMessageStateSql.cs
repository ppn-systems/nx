// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Messaging;

/// <summary>Hand-written PostgreSQL statements for reactions and recalls written onto a stored message.</summary>
internal static class ChannelMessageStateSql
{
    // $4 = the customer's reaction (otherwise the agents'). A no-op update does not fire the delivery relay.
    internal const string SetReaction = $"""
        UPDATE omni_message
        SET customer_reaction = CASE WHEN $4 THEN $3 ELSE customer_reaction END,
            agent_reaction = CASE WHEN $4 THEN agent_reaction ELSE $3 END
        WHERE organization_id = $1 AND id = $2 AND direction <> {MessageDirectionInternalNote}
          AND (CASE WHEN $4 THEN customer_reaction ELSE agent_reaction END) <> $3
        RETURNING id;
        """;

    internal const string SetReactionByProviderId = $"""
        UPDATE omni_message AS m
        SET customer_reaction = CASE WHEN $6 THEN $5 ELSE m.customer_reaction END,
            agent_reaction = CASE WHEN $6 THEN m.agent_reaction ELSE $5 END
        FROM omni_conversation AS c
        WHERE m.organization_id = $1 AND c.organization_id = m.organization_id AND c.id = m.conversation_id
          AND c.channel_account_id = $2 AND c.provider_thread_id = $3
          AND (m.provider_message_id = $4 OR m.provider_cli_message_id = $4)
          AND m.direction <> {MessageDirectionInternalNote}
          AND (CASE WHEN $6 THEN m.customer_reaction ELSE m.agent_reaction END) <> $5
        RETURNING m.id;
        """;

    internal const string FindMessageByProviderId = $"""
        SELECT m.id
        FROM omni_message AS m
        JOIN omni_conversation AS c ON c.organization_id = m.organization_id AND c.id = m.conversation_id
        WHERE m.organization_id = $1 AND c.channel_account_id = $2 AND c.provider_thread_id = $3
          AND (m.provider_message_id = $4 OR m.provider_cli_message_id = $4)
          AND m.direction <> {MessageDirectionInternalNote};
        """;

    internal const string MarkRecalledByProviderId = $"""
        UPDATE omni_message AS m
        SET recalled_at = $5
        FROM omni_conversation AS c
        WHERE m.organization_id = $1 AND c.organization_id = m.organization_id AND c.id = m.conversation_id
          AND c.channel_account_id = $2 AND c.provider_thread_id = $3
          AND m.provider_message_id = $4 AND m.direction <> {MessageDirectionInternalNote} AND m.recalled_at IS NULL
        RETURNING m.id;
        """;

    internal const string FindRecalledByProviderId = $"""
        SELECT m.id
        FROM omni_message AS m
        JOIN omni_conversation AS c ON c.organization_id = m.organization_id AND c.id = m.conversation_id
        WHERE m.organization_id = $1 AND c.channel_account_id = $2 AND c.provider_thread_id = $3
          AND m.provider_message_id = $4 AND m.direction <> {MessageDirectionInternalNote} AND m.recalled_at IS NOT NULL;
        """;
}
