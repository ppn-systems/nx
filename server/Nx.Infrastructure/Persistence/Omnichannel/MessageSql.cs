// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>Hand-written PostgreSQL statements for message reads.</summary>
internal static class MessageSql
{
    private const string MessageColumns = """
        organization_id, conversation_id, seq, id, direction, provider_message_id, client_message_id, sender_member_id,
               body, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes,
               delivery_state, created_at, provider_cli_message_id, quoted_message_id, recalled_at, customer_reaction,
               agent_reaction, sender_provider_user_id, sender_display_name,
               COALESCE((SELECT mc.mod_seq FROM omni_message_change AS mc
                         WHERE mc.organization_id = omni_message.organization_id
                           AND mc.conversation_id = omni_message.conversation_id AND mc.seq = omni_message.seq), 0) AS mod_seq,
               failure_reason
        """;

    internal const string GetMessage = $"""
        SELECT {MessageColumns}
        FROM omni_message
        WHERE organization_id = $1 AND id = $2;
        """;

    // The delta sync: rows that are new or changed after the cursor $3, in cursor order (ix_omni_message_change).
    internal const string GetChangedMessages = $"""
        SELECT {MessageColumns}
        FROM (SELECT seq AS changed_seq, mod_seq AS changed_mod_seq
              FROM omni_message_change
              WHERE organization_id = $1 AND conversation_id = $2 AND mod_seq > $3
              ORDER BY mod_seq
              LIMIT $4) AS changed
        JOIN omni_message ON omni_message.organization_id = $1 AND omni_message.conversation_id = $2
            AND omni_message.seq = changed.changed_seq
        ORDER BY changed.changed_mod_seq;
        """;

    // Newest of the rows below $3 first (the page adjacent to $3); the store returns them ascending.
    internal const string GetOlderMessages = $"""
        SELECT {MessageColumns}
        FROM omni_message
        WHERE organization_id = $1 AND conversation_id = $2 AND seq < $3
        ORDER BY seq DESC
        LIMIT $4;
        """;

    // The pivot of an older-history fetch: the lowest-seq stored row that carries a provider id.
    internal const string GetOldestProviderMessageAnchor = $"""
        SELECT provider_message_id, created_at
        FROM omni_message
        WHERE organization_id = $1 AND conversation_id = $2
          AND provider_message_id IS NOT NULL AND direction <> {MessageDirectionInternalNote}
        ORDER BY seq
        LIMIT 1;
        """;

    internal const string GetLatestInboundProviderMessageId = $"""
        SELECT provider_message_id
        FROM omni_message
        WHERE organization_id = $1 AND conversation_id = $2 AND direction = {MessageDirectionInbound}
          AND provider_message_id IS NOT NULL AND seq > $3 AND seq <= $4
        ORDER BY seq DESC
        LIMIT 1;
        """;

    internal const string GetMessageBySeq = $"""
        SELECT {MessageColumns}
        FROM omni_message
        WHERE organization_id = $1 AND conversation_id = $2 AND seq = $3;
        """;
}
