// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Messaging;

/// <summary>Hand-written PostgreSQL statements for reaction jobs.</summary>
internal static class MessageActionSql
{
    internal const string InsertReactionJob = $"""
        INSERT INTO omni_outbound_job (
            organization_id, id, channel_account_id, conversation_id, message_id, state, due_at, created_at, updated_at,
            kind, reaction, requested_by_member_id)
        SELECT m.organization_id, $3, c.channel_account_id, c.id, m.id, {OutboundJobStatePending}, $4, $4, $4, {OutboundJobKindReact}, $7, $5
        FROM omni_message AS m
        JOIN omni_conversation AS c
          ON c.organization_id = m.organization_id AND c.id = m.conversation_id
        WHERE m.organization_id = $1 AND m.conversation_id = $2 AND m.id = $6
        RETURNING id;
        """;

    internal const string GetActionDispatch = $"""
        SELECT j.message_id, c.provider_thread_id, m.provider_message_id, m.provider_cli_message_id, j.reaction, c.kind
        FROM omni_outbound_job AS j
        JOIN omni_message AS m
          ON m.organization_id = j.organization_id AND m.id = j.message_id
        JOIN omni_conversation AS c
          ON c.organization_id = j.organization_id AND c.id = j.conversation_id
        WHERE j.organization_id = $1 AND j.id = $2 AND j.kind = {OutboundJobKindReact}
          AND m.direction <> {MessageDirectionInternalNote}
          AND m.provider_message_id IS NOT NULL AND m.provider_cli_message_id IS NOT NULL;
        """;

    internal const string CompleteActionJob = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStateSent}, last_error = '', updated_at = now()
        WHERE organization_id = $1 AND id = $2 AND kind = {OutboundJobKindReact}
        RETURNING id;
        """;
}
