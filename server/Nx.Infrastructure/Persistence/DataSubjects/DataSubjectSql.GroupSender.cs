// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.DataSubjects;

/// <summary>
/// Hand-written SQL for Zalo group-sender data-subject requests. A sender is identified by
/// (organization, channel account, provider user id); only group conversations are ever read or changed.
/// </summary>
internal static partial class DataSubjectSql
{
    // $2 channel account, $3 provider user id.
    internal const string GroupSenderExists = $"""
        SELECT EXISTS (
            SELECT 1
            FROM omni_message m
            JOIN omni_conversation c ON c.organization_id = m.organization_id AND c.id = m.conversation_id
            WHERE m.organization_id = $1
              AND c.organization_id = $1
              AND c.channel_account_id = $2
              AND c.kind = {ChannelConversationKindGroup}
              AND m.sender_provider_user_id = $3);
        """;

    // $2 channel account, $3 provider user id, $4/$5 keyset position, $6 page size. Recalled rows are included.
    internal const string GroupSenderListMessages = $"""
        SELECT m.id, m.conversation_id, m.seq, m.created_at, m.recalled_at, m.body, m.sender_display_name,
               m.attachment_object_id, m.attachment_file_name, m.attachment_content_type, m.attachment_size_bytes
        FROM omni_message m
        JOIN omni_conversation c ON c.organization_id = m.organization_id AND c.id = m.conversation_id
        WHERE m.organization_id = $1
          AND c.organization_id = $1
          AND c.channel_account_id = $2
          AND c.kind = {ChannelConversationKindGroup}
          AND m.sender_provider_user_id = $3
          AND (m.created_at, m.id) > ($4::timestamptz, $5::uuid)
        ORDER BY m.created_at, m.id
        LIMIT $6;
        """;

    // $2 channel account, $3 provider user id, $4 pseudonym, $5 batch. Replaces the identity only; the rows that were changed
    // stop matching $3, so the batch loop is idempotent and resumable.
    internal const string GroupSenderAnonymiseBatch = $"""
        WITH victims AS (
            SELECT m.conversation_id, m.seq
            FROM omni_message m
            JOIN omni_conversation c ON c.organization_id = m.organization_id AND c.id = m.conversation_id
            WHERE m.organization_id = $1
              AND c.organization_id = $1
              AND c.channel_account_id = $2
              AND c.kind = {ChannelConversationKindGroup}
              AND m.sender_provider_user_id = $3
            ORDER BY m.conversation_id, m.seq
            LIMIT $5
            FOR UPDATE OF m)
        UPDATE omni_message m
        SET sender_provider_user_id = $4,
            sender_display_name = NULL
        FROM victims v
        WHERE m.organization_id = $1 AND m.conversation_id = v.conversation_id AND m.seq = v.seq;
        """;
}
