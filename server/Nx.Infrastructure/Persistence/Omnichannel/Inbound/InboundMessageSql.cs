// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Inbound;

/// <summary>Hand-written PostgreSQL statements for applying an inbound message: contact, identity, conversation and message rows.</summary>
internal static class InboundMessageSql
{
    internal const string FindIdentityContact = """
        SELECT contact_id
        FROM omni_channel_identity
        WHERE organization_id = $1 AND channel_account_id = $2 AND provider_user_id = $3;
        """;

    internal const string InsertContact = """
        INSERT INTO omni_contact (organization_id, id, display_name, provider_display_name, created_at, updated_at)
        VALUES ($1, $2, $3, $3, $4, $4);
        """;

    // Provider data writes provider_display_name only; the effective name keeps an agent override (never overwritten).
    // This one is for a group title; a customer's name goes through UpdateContactCustomerName.
    internal const string UpdateContactProviderName = """
        UPDATE omni_contact
        SET provider_display_name = $3,
            display_name = COALESCE(display_name_override, $3),
            updated_at = $4
        WHERE organization_id = $1 AND id = $2 AND provider_display_name <> $3;
        """;

    // A customer's name, from one identity of the contact. A contact with one identity follows its provider. A merged contact
    // keeps the name it has, unless that name is only the thread id (the provider user id) of one of its identities.
    internal const string UpdateContactCustomerName = """
        UPDATE omni_contact AS c
        SET provider_display_name = $3,
            display_name = COALESCE(c.display_name_override, $3),
            updated_at = $4
        WHERE c.organization_id = $1 AND c.id = $2 AND c.provider_display_name <> $3
          AND (c.provider_display_name = ''
               OR (SELECT COUNT(*) FROM omni_channel_identity AS i WHERE i.organization_id = $1 AND i.contact_id = c.id) <= 1
               OR EXISTS (SELECT 1
                          FROM omni_channel_identity AS t
                          WHERE t.organization_id = $1 AND t.contact_id = c.id AND t.provider_user_id = c.provider_display_name));
        """;

    // Detection never overwrites an agent-entered phone (phone_source = 2).
    internal const string SetDetectedPhone = $"""
        UPDATE omni_contact
        SET phone = $3, phone_source = {ContactPhoneSourceDetected}, updated_at = $4
        WHERE organization_id = $1 AND id = $2 AND phone_source <> {ContactPhoneSourceAgent} AND phone IS DISTINCT FROM $3;
        """;

    internal const string InsertIdentity = """
        INSERT INTO omni_channel_identity (
            organization_id, id, contact_id, channel_account_id, provider_user_id, display_name, avatar_url, created_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8)
        ON CONFLICT (organization_id, channel_account_id, provider_user_id) DO NOTHING;
        """;

    internal const string DeleteContact = """
        DELETE FROM omni_contact
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string UpdateIdentityProfile = """
        UPDATE omni_channel_identity
        SET display_name = COALESCE(NULLIF($4, ''), display_name), avatar_url = COALESCE($5, avatar_url)
        WHERE organization_id = $1 AND channel_account_id = $2 AND provider_user_id = $3;
        """;

    internal const string InsertConversation = $"""
        INSERT INTO omni_conversation (
            organization_id, id, channel_account_id, contact_id, provider_thread_id, state, created_at, updated_at, kind)
        VALUES ($1, $2, $3, $4, $5, {ConversationStateOpen}, $6, $6, $7)
        ON CONFLICT (organization_id, channel_account_id, provider_thread_id) DO NOTHING;
        """;

    // Held until commit, so neither a merge nor an erasure can take the contact away before its new conversation is
    // visible to it. One in progress is waited for, and the row then shows that the contact is gone. FOR NO KEY UPDATE,
    // because a weaker lock does not wait for the erasure's scrub of the contact row.
    internal const string LockContactForNewConversation = """
        SELECT merged_into_id IS NOT NULL OR erased_at IS NOT NULL
        FROM omni_contact
        WHERE organization_id = $1 AND id = $2
        FOR NO KEY UPDATE;
        """;

    // The conversation is locked before its contact is written: the lock order of a contact merge.
    internal const string LockConversationByThread = """
        SELECT id, last_seq, kind, contact_id, assignee_member_ids, last_inbound_at IS NULL
        FROM omni_conversation
        WHERE organization_id = $1 AND channel_account_id = $2 AND provider_thread_id = $3
        FOR UPDATE;
        """;

    // A group's member count follows the connector's cached group list; only a group row is ever touched.
    internal const string UpdateGroupMemberCount = $"""
        UPDATE omni_conversation
        SET group_member_count = $3
        WHERE organization_id = $1 AND id = $2 AND kind = {ChannelConversationKindGroup} AND group_member_count <> $3;
        """;

    internal const string InsertProviderMessage = $"""
        INSERT INTO omni_message (
            organization_id, conversation_id, seq, id, direction, provider_message_id, body,
            attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes,
            delivery_state, created_at, provider_cli_message_id, quoted_message_id,
            sender_provider_user_id, sender_display_name)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14,
                (SELECT q.id
                 FROM omni_message AS q
                 WHERE q.organization_id = $1 AND q.conversation_id = $2 AND q.provider_message_id = $15::text AND q.direction <> {MessageDirectionInternalNote}),
                $16, $17)
        ON CONFLICT (organization_id, conversation_id, provider_message_id) WHERE provider_message_id IS NOT NULL DO NOTHING
        RETURNING seq;
        """;

    // A replay (for example the account's own echo of a message Nx sent) back-fills a cli id the send did not return.
    internal const string FillProviderCliMessageId = $"""
        UPDATE omni_message
        SET provider_cli_message_id = $4
        WHERE organization_id = $1 AND conversation_id = $2 AND provider_message_id = $3
          AND provider_cli_message_id IS NULL AND direction <> {MessageDirectionInternalNote};
        """;

    // A customer's message older than everything stored still opens the reply window. Run under the conversation lock.
    internal const string RaiseLastInbound = """
        UPDATE omni_conversation
        SET last_inbound_at = $3, updated_at = $4
        WHERE organization_id = $1 AND id = $2 AND (last_inbound_at IS NULL OR last_inbound_at < $3);
        """;

    internal const string FindMessageByProviderId = """
        SELECT seq, id
        FROM omni_message
        WHERE organization_id = $1 AND conversation_id = $2 AND provider_message_id = $3;
        """;

    // The lowest-seq stored row of a conversation, read under the conversation lock to place an inbound row. The card of a
    // friend request is not a row to place against: what the person writes is new, also when it is a little older.
    internal const string GetFirstStoredMessageEdge = """
        SELECT m.seq, m.created_at
        FROM omni_message AS m
        WHERE m.organization_id = $1 AND m.conversation_id = $2
          AND NOT EXISTS (SELECT 1 FROM omni_friend_invite AS f
                          WHERE f.organization_id = $1 AND f.conversation_id = $2 AND f.seq = m.seq)
        ORDER BY m.seq
        LIMIT 1;
        """;

    // Whether the conversation has a friend request card and no message besides cards and the row at $3.
    internal const string HoldsOnlyCards = """
        SELECT EXISTS (SELECT 1 FROM omni_friend_invite WHERE organization_id = $1 AND conversation_id = $2)
           AND NOT EXISTS (SELECT 1
                           FROM omni_message AS m
                           WHERE m.organization_id = $1 AND m.conversation_id = $2 AND m.seq <> $3
                             AND NOT EXISTS (SELECT 1 FROM omni_friend_invite AS f
                                             WHERE f.organization_id = $1 AND f.conversation_id = $2 AND f.seq = m.seq));
        """;
}
