// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Messaging;

/// <summary>Hand-written PostgreSQL statements for authoring an outbound message and queueing its send jobs.</summary>
internal static class OutboundMessageSql
{
    internal const string LockConversationById = """
        SELECT channel_account_id, last_seq
        FROM omni_conversation
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    internal const string InsertAuthoredMessage = $"""
        INSERT INTO omni_message (
            organization_id, conversation_id, seq, id, direction, client_message_id, sender_member_id, body,
            attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes,
            delivery_state, created_at, quoted_message_id)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14,
                (SELECT q.id
                 FROM omni_message AS q
                 WHERE q.organization_id = $1 AND q.conversation_id = $2 AND q.id = $15 AND q.direction <> {MessageDirectionInternalNote}))
        ON CONFLICT (organization_id, conversation_id, client_message_id) WHERE client_message_id IS NOT NULL DO NOTHING
        RETURNING seq;
        """;

    internal const string InsertOutboundMention = """
        INSERT INTO omni_message_mention (organization_id, conversation_id, seq, ordinal, provider_user_id, offset_chars, length_chars)
        VALUES ($1, $2, $3, $4, $5, $6, $7);
        """;

    internal const string FindMessageByClientId = """
        SELECT seq, id
        FROM omni_message
        WHERE organization_id = $1 AND conversation_id = $2 AND client_message_id = $3;
        """;

    internal const string FindJobIdForMessage = $"""
        SELECT id
        FROM omni_outbound_job
        WHERE organization_id = $1 AND message_id = $2 AND kind = {OutboundJobKindSend}
        ORDER BY part
        LIMIT 1;
        """;

    internal const string InsertOutboundJob = $"""
        INSERT INTO omni_outbound_job (
            organization_id, id, channel_account_id, conversation_id, message_id, state, due_at, created_at, updated_at,
            kind, reaction, part)
        VALUES ($1, $2, $3, $4, $5, {OutboundJobStatePending}, $6, $6, $6, $7, $8, $9);
        """;
}
