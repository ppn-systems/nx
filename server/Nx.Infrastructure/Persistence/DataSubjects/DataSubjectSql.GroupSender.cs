// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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
               m.attachment_object_id, m.attachment_file_name, m.attachment_content_type, m.attachment_size_bytes,
               p.option_texts, m.attachment_removed_at
        FROM omni_message m
        JOIN omni_conversation c ON c.organization_id = m.organization_id AND c.id = m.conversation_id
        LEFT JOIN omni_poll p ON p.organization_id = m.organization_id AND p.conversation_id = m.conversation_id AND p.seq = m.seq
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

    // $2 channel account, $3 provider user id, $4 pseudonym, $5 batch. Rewrites the addressed id only (offsets stay); changed rows
    // stop matching $3, so the batch loop is idempotent and resumable.
    internal const string GroupMentionAnonymiseBatch = $"""
        WITH victims AS (
            SELECT mn.conversation_id, mn.seq, mn.ordinal
            FROM omni_message_mention mn
            JOIN omni_conversation c ON c.organization_id = mn.organization_id AND c.id = mn.conversation_id
            WHERE mn.organization_id = $1
              AND c.organization_id = $1
              AND c.channel_account_id = $2
              AND c.kind = {ChannelConversationKindGroup}
              AND mn.provider_user_id = $3
            ORDER BY mn.conversation_id, mn.seq, mn.ordinal
            LIMIT $5
            FOR UPDATE OF mn)
        UPDATE omni_message_mention mn
        SET provider_user_id = $4
        FROM victims v
        WHERE mn.organization_id = $1
          AND mn.conversation_id = v.conversation_id
          AND mn.seq = v.seq
          AND mn.ordinal = v.ordinal;
        """;

    // $2 channel account, $3 provider user id, $4/$5 keyset position (message id, ordinal), $6 page size. Ids and offsets only.
    internal const string GroupMentionList = $"""
        SELECT m.id, mn.conversation_id, mn.seq, mn.ordinal, mn.offset_chars, mn.length_chars
        FROM omni_message_mention mn
        JOIN omni_message m ON m.organization_id = mn.organization_id AND m.conversation_id = mn.conversation_id AND m.seq = mn.seq
        JOIN omni_conversation c ON c.organization_id = mn.organization_id AND c.id = mn.conversation_id
        WHERE mn.organization_id = $1
          AND m.organization_id = $1
          AND c.organization_id = $1
          AND c.channel_account_id = $2
          AND c.kind = {ChannelConversationKindGroup}
          AND mn.provider_user_id = $3
          AND (m.id, mn.ordinal) > ($4::uuid, $5::smallint)
        ORDER BY m.id, mn.ordinal
        LIMIT $6;
        """;
}
