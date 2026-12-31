// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Conversations;

/// <summary>Hand-written SQL of the group participants read; every statement filters by <c>organization_id = $1</c>.</summary>
internal static class GroupParticipantSql
{
    internal const string ListByConversation = $"""
        SELECT p.sender_provider_user_id, p.sender_display_name, p.created_at
        FROM (
            SELECT DISTINCT ON (m.sender_provider_user_id)
                   m.sender_provider_user_id, m.sender_display_name, m.created_at
            FROM omni_message m
            JOIN omni_conversation c ON c.organization_id = m.organization_id AND c.id = m.conversation_id
            WHERE m.organization_id = $1
              AND c.organization_id = $1
              AND m.conversation_id = $2
              AND c.kind = {ChannelConversationKindGroup}
              AND m.direction = {MessageDirectionInbound}
              AND m.sender_provider_user_id IS NOT NULL
              AND m.sender_display_name IS NOT NULL
            ORDER BY m.sender_provider_user_id, m.seq DESC) p
        ORDER BY p.created_at DESC, p.sender_provider_user_id
        LIMIT $3;
        """;

    internal const string FilterKnownSenders = $"""
        SELECT DISTINCT m.sender_provider_user_id
        FROM omni_message m
        JOIN omni_conversation c ON c.organization_id = m.organization_id AND c.id = m.conversation_id
        WHERE m.organization_id = $1
          AND c.organization_id = $1
          AND m.conversation_id = $2
          AND c.kind = {ChannelConversationKindGroup}
          AND m.direction = {MessageDirectionInbound}
          AND m.sender_provider_user_id = ANY($3)
          AND m.sender_display_name IS NOT NULL;
        """;
}
