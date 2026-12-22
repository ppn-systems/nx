// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// Hand-written PostgreSQL statements for the omnichannel store. Every tenant statement is scoped by
/// <c>organization_id</c>; the two global registry reads are allowlisted in the tenant isolation guard test.
/// </summary>
internal static class OmnichannelSql
{
    private const string AccountColumns = """
        organization_id, id, channel_kind, display_name, external_account_uid, state, state_reason, proxy_url,
               created_by_member_id, created_at, updated_at, last_connected_at, manager_member_id
        """;

    private const string ConversationColumns = """
        organization_id, id, channel_account_id, contact_id, provider_thread_id, state, last_seq, last_message_at,
               last_inbound_at, assignee_member_ids, created_at, updated_at,
               waiting_since, previous_assignee_member_ids, escalation_count::int, kind, group_member_count,
               (SELECT COALESCE(max(mm.mod_seq), 0) FROM omni_message_change AS mm
                 WHERE mm.organization_id = omni_conversation.organization_id AND mm.conversation_id = omni_conversation.id)
        """;

    private const string MessageColumns = """
        organization_id, conversation_id, seq, id, direction, provider_message_id, client_message_id, sender_member_id,
               body, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes,
               delivery_state, created_at, provider_cli_message_id, quoted_message_id, recalled_at, customer_reaction,
               agent_reaction, sender_provider_user_id, sender_display_name,
               COALESCE((SELECT mc.mod_seq FROM omni_message_change AS mc
                         WHERE mc.organization_id = omni_message.organization_id
                           AND mc.conversation_id = omni_message.conversation_id AND mc.seq = omni_message.seq), 0) AS mod_seq
        """;

    private const string CommandColumns = """
        organization_id, id, channel_kind, channel_account_id, kind, state, requested_by_member_id, result::text,
               created_at, updated_at, expires_at
        """;

    // ---- Global (no RLS) registry reads: allowlisted in SqlTenantIsolationGuardTests ----

    internal const string ListRegisteredChannelAccounts = """
        SELECT channel_account_id, organization_id
        FROM omni_channel_account_registry
        WHERE channel_kind = $1
        ORDER BY created_at, channel_account_id;
        """;

    internal const string ListOrganizationIds = """
        SELECT id
        FROM organization
        ORDER BY id;
        """;

    internal const string InsertRegistryRow = """
        INSERT INTO omni_channel_account_registry (channel_account_id, organization_id, channel_kind)
        VALUES ($1, $2, $3)
        ON CONFLICT (channel_account_id) DO NOTHING;
        """;

    // ---- Accounts ----

    internal const string UpsertChannelAccount = $"""
        INSERT INTO omni_channel_account (
            organization_id, id, channel_kind, display_name, external_account_uid, state, state_reason, proxy_url,
            created_by_member_id, created_at, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $10)
        ON CONFLICT (organization_id, id) DO UPDATE
            SET display_name = EXCLUDED.display_name,
                proxy_url = EXCLUDED.proxy_url,
                updated_at = EXCLUDED.updated_at
        RETURNING {AccountColumns};
        """;

    internal const string FindChannelAccountByExternalUid = $"""
        SELECT {AccountColumns}
        FROM omni_channel_account
        WHERE organization_id = $1 AND channel_kind = $2 AND external_account_uid = $3;
        """;

    internal const string GetChannelAccount = $"""
        SELECT {AccountColumns}
        FROM omni_channel_account
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string ListChannelAccounts = $"""
        SELECT {AccountColumns}
        FROM omni_channel_account
        WHERE organization_id = $1
        ORDER BY created_at, id;
        """;

    internal const string SetChannelAccountState = $"""
        UPDATE omni_channel_account
        SET state = $3,
            state_reason = $4,
            updated_at = now(),
            last_connected_at = CASE WHEN $3 = {ChannelAccountStateActive} THEN now() ELSE last_connected_at END
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string LockChannelAccountManager = """
        SELECT manager_member_id
        FROM omni_channel_account
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    internal const string SetChannelAccountManager = """
        UPDATE omni_channel_account
        SET manager_member_id = $3,
            updated_at = now()
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string SaveSessionMaterial = """
        UPDATE omni_channel_account
        SET session_material_encrypted = $3,
            external_account_uid = $4,
            display_name = $5,
            updated_at = now()
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string GetSessionMaterial = """
        SELECT session_material_encrypted
        FROM omni_channel_account
        WHERE organization_id = $1 AND id = $2;
        """;

    // ---- Inbound events ----

    // A row awaits media while an attachment still carries a provider URL; the connector re-hosts it within the hold.
    private const string AwaitsMedia = "jsonb_path_exists(c.payload, '$.attachments[*].sourceUrl')";

    internal const string TryEnqueueInboundEvent = """
        INSERT INTO omni_inbound_event (organization_id, id, channel_account_id, provider_event_key, payload, received_at)
        VALUES ($1, $2, $3, $4, $5::jsonb, $6)
        ON CONFLICT (organization_id, channel_account_id, provider_event_key) DO NOTHING;
        """;

    internal const string ClaimInboundEvents = $"""
        UPDATE omni_inbound_event AS e
        SET claimed_at = now(), attempts = e.attempts + 1
        WHERE e.organization_id = $1
          AND e.id IN (
              SELECT c.id
              FROM omni_inbound_event AS c
              WHERE c.organization_id = $1
                AND c.processed_at IS NULL
                AND c.dead_lettered_at IS NULL
                AND (c.next_attempt_at IS NULL OR c.next_attempt_at <= now())
                AND (c.claimed_at IS NULL OR c.claimed_at < now() - interval '5 minutes')
                AND NOT ({AwaitsMedia}
                         AND c.received_at > now() - interval '10 minutes')
              ORDER BY c.received_at, c.id
              LIMIT $2
              FOR UPDATE SKIP LOCKED)
        RETURNING e.organization_id, e.id, e.channel_account_id, e.provider_event_key, e.payload::text, e.received_at, e.attempts,
            (SELECT a.channel_kind FROM omni_channel_account AS a WHERE a.organization_id = e.organization_id AND a.id = e.channel_account_id) AS channel_kind,
            (SELECT a.state FROM omni_channel_account AS a WHERE a.organization_id = e.organization_id AND a.id = e.channel_account_id) AS channel_account_state;
        """;

    internal const string ClaimMediaEvents = $"""
        UPDATE omni_inbound_event AS e
        SET claimed_at = now(), attempts = e.attempts + 1
        WHERE e.organization_id = $1
          AND e.id IN (
              SELECT c.id
              FROM omni_inbound_event AS c
              WHERE c.organization_id = $1
                AND c.channel_account_id = $2
                AND c.processed_at IS NULL
                AND c.dead_lettered_at IS NULL
                AND {AwaitsMedia}
                AND c.received_at > now() - interval '10 minutes'
                AND (c.next_attempt_at IS NULL OR c.next_attempt_at <= now())
                AND (c.claimed_at IS NULL OR c.claimed_at < now() - interval '2 minutes')
              ORDER BY c.received_at, c.id
              LIMIT $3
              FOR UPDATE SKIP LOCKED)
        RETURNING e.organization_id, e.id, e.channel_account_id, e.provider_event_key, e.payload::text, e.received_at, e.attempts,
            (SELECT a.channel_kind FROM omni_channel_account AS a WHERE a.organization_id = e.organization_id AND a.id = e.channel_account_id) AS channel_kind,
            (SELECT a.state FROM omni_channel_account AS a WHERE a.organization_id = e.organization_id AND a.id = e.channel_account_id) AS channel_account_state;
        """;

    internal const string CompleteMedia = $"""
        UPDATE omni_inbound_event AS c
        SET payload = $3::jsonb, claimed_at = NULL, next_attempt_at = NULL, attempts = 0, last_error = COALESCE($4, '')
        WHERE c.organization_id = $1
          AND c.id = $2
          AND c.processed_at IS NULL
          AND c.dead_lettered_at IS NULL
          AND {AwaitsMedia};
        """;

    internal const string NotifyInboundEvent = """
        SELECT pg_notify('nx_omni_inbound', e.organization_id::text || ':' || e.id::text)
        FROM omni_inbound_event AS e
        WHERE e.organization_id = $1 AND e.id = $2;
        """;

    internal const string ReleaseMedia = $"""
        UPDATE omni_inbound_event AS c
        SET claimed_at = NULL, last_error = $3, next_attempt_at = now() + make_interval(secs => $4)
        WHERE c.organization_id = $1
          AND c.id = $2
          AND c.processed_at IS NULL
          AND c.dead_lettered_at IS NULL
          AND {AwaitsMedia};
        """;

    internal const string MarkInboundEventProcessed = """
        UPDATE omni_inbound_event
        SET processed_at = now(), last_error = ''
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string RedactProcessedInboundEventPayloads = """
        UPDATE omni_inbound_event AS e
        SET payload = '{}'::jsonb
        WHERE e.organization_id = $1
          AND e.id IN (
              SELECT c.id
              FROM omni_inbound_event AS c
              WHERE c.organization_id = $1
                AND c.processed_at IS NOT NULL
                AND c.processed_at < $2
                AND c.payload <> '{}'::jsonb
              ORDER BY c.processed_at, c.id
              LIMIT $3
              FOR UPDATE SKIP LOCKED);
        """;

    internal const string ReleaseInboundEvent = """
        UPDATE omni_inbound_event
        SET claimed_at = NULL, last_error = $3, next_attempt_at = now() + make_interval(secs => $4)
        WHERE organization_id = $1 AND id = $2 AND processed_at IS NULL AND dead_lettered_at IS NULL;
        """;

    internal const string DeadLetterInboundEvent = """
        UPDATE omni_inbound_event
        SET claimed_at = NULL, next_attempt_at = NULL, dead_lettered_at = now(), last_error = $3
        WHERE organization_id = $1 AND id = $2 AND processed_at IS NULL AND dead_lettered_at IS NULL;
        """;

    internal const string CountDeadLetteredInboundEvents = """
        SELECT count(*) FROM omni_inbound_event
        WHERE organization_id = $1 AND dead_lettered_at IS NOT NULL AND processed_at IS NULL;
        """;

    // ---- Inbound message pipeline ----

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
    internal const string UpdateContactProviderName = """
        UPDATE omni_contact
        SET provider_display_name = $3,
            display_name = COALESCE(display_name_override, $3),
            updated_at = $4
        WHERE organization_id = $1 AND id = $2 AND provider_display_name <> $3;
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
        SET display_name = $4, avatar_url = COALESCE($5, avatar_url)
        WHERE organization_id = $1 AND channel_account_id = $2 AND provider_user_id = $3;
        """;

    internal const string InsertConversation = $"""
        INSERT INTO omni_conversation (
            organization_id, id, channel_account_id, contact_id, provider_thread_id, state, created_at, updated_at, kind)
        VALUES ($1, $2, $3, $4, $5, {ConversationStateOpen}, $6, $6, $7)
        ON CONFLICT (organization_id, channel_account_id, provider_thread_id) DO NOTHING;
        """;

    internal const string LockConversationByThread = """
        SELECT id, last_seq, kind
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

    internal const string FindMessageByProviderId = """
        SELECT seq, id
        FROM omni_message
        WHERE organization_id = $1 AND conversation_id = $2 AND provider_message_id = $3;
        """;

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

    // ---- Outbound ----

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

    internal const string ClaimOutboundJobs = $"""
        UPDATE omni_outbound_job AS j
        SET state = {OutboundJobStateSending}, attempts = j.attempts + 1, claimed_at = now(), send_started_at = NULL, updated_at = now()
        WHERE j.organization_id = $1
          AND j.id IN (
              SELECT c.id
              FROM omni_outbound_job AS c
              WHERE c.organization_id = $1
                AND c.channel_account_id = $2
                AND c.state = {OutboundJobStatePending}
                AND c.due_at <= now()
                AND (c.part <> 2 OR NOT EXISTS (
                    SELECT 1
                    FROM omni_outbound_job AS p
                    WHERE p.organization_id = c.organization_id AND p.message_id = c.message_id
                      AND p.kind = {OutboundJobKindSend} AND p.part = 1 AND p.state <> {OutboundJobStateSent}))
              ORDER BY c.due_at, c.id
              LIMIT $3
              FOR UPDATE SKIP LOCKED)
        RETURNING j.organization_id, j.id, j.channel_account_id, j.conversation_id, j.message_id, j.state, j.attempts,
                  j.due_at, j.last_error, j.provider_message_id, j.kind, j.reaction;
        """;

    internal const string GetOutboundDispatch = """
        SELECT j.id, j.channel_account_id, j.conversation_id, j.message_id, c.provider_thread_id, m.body, m.attachment_object_id,
               m.quoted_message_id, j.part, c.kind
        FROM omni_outbound_job AS j
        JOIN omni_conversation AS c
          ON c.organization_id = j.organization_id AND c.id = j.conversation_id
        JOIN omni_message AS m
          ON m.organization_id = j.organization_id AND m.id = j.message_id
        WHERE j.organization_id = $1 AND j.id = $2;
        """;

    internal const string GetOutboundMentions = """
        SELECT mn.provider_user_id, mn.offset_chars, mn.length_chars
        FROM omni_outbound_job AS j
        JOIN omni_message AS m
          ON m.organization_id = j.organization_id AND m.id = j.message_id
        JOIN omni_message_mention AS mn
          ON mn.organization_id = j.organization_id AND mn.conversation_id = m.conversation_id AND mn.seq = m.seq
        WHERE j.organization_id = $1 AND j.id = $2
        ORDER BY mn.ordinal;
        """;

    // ---- Media re-hosting ----

    internal const string GetMediaObject = $"""
        SELECT organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes,
               image_width, image_height, status, created_at, committed_at
        FROM storage_object
        WHERE organization_id = $1 AND id = $2 AND purpose IN ({StorageObjectPurposeChatAttachment}, {StorageObjectPurposeOmniMedia}) AND status = {StorageObjectStatusCommitted};
        """;

    internal const string InsertOmniMediaObject = $"""
        INSERT INTO storage_object (
            organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes,
            image_width, image_height, status, created_at, committed_at)
        VALUES ($1, $2, NULL, NULL, {StorageObjectPurposeOmniMedia}, $3, $4, $5, $6, $7, $8, {StorageObjectStatusCommitted}, $9, $9)
        ON CONFLICT (organization_id, id) DO NOTHING;
        """;

    internal const string GetContactAvatarState = """
        SELECT c.id, c.avatar_source_hash
        FROM omni_channel_identity AS i
        JOIN omni_contact AS c
          ON c.organization_id = i.organization_id AND c.id = i.contact_id
        WHERE i.organization_id = $1 AND i.channel_account_id = $2 AND i.provider_user_id = $3;
        """;

    internal const string SetContactAvatar = $"""
        UPDATE omni_contact AS c
        SET avatar_object_id = o.id, avatar_source_hash = $4, updated_at = now()
        FROM storage_object AS o
        WHERE c.organization_id = $1 AND c.id = $2
          AND o.organization_id = c.organization_id AND o.id = $3 AND o.purpose = {StorageObjectPurposeOmniMedia} AND o.status = {StorageObjectStatusCommitted}
        RETURNING c.id;
        """;

    internal const string GetOutboundAttachment = $"""
        SELECT o.object_key, o.original_file_name, o.content_type, o.size_bytes
        FROM omni_outbound_job AS j
        JOIN omni_message AS m
          ON m.organization_id = j.organization_id AND m.id = j.message_id
        JOIN storage_object AS o
          ON o.organization_id = m.organization_id AND o.id = m.attachment_object_id
        WHERE j.organization_id = $1 AND j.id = $2 AND o.status = {StorageObjectStatusCommitted};
        """;

    internal const string ListMediaReferences = """
        SELECT c.channel_account_id, c.assignee_member_ids
        FROM omni_message AS m
        JOIN omni_conversation AS c
          ON c.organization_id = m.organization_id AND c.id = m.conversation_id
        WHERE m.organization_id = $1 AND m.attachment_object_id = $2
        UNION
        SELECT c.channel_account_id, c.assignee_member_ids
        FROM omni_contact AS ct
        JOIN omni_conversation AS c
          ON c.organization_id = ct.organization_id AND c.contact_id = ct.id
        WHERE ct.organization_id = $1 AND ct.avatar_object_id = $2
        LIMIT 200;
        """;

    internal const string CompleteOutboundJob = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStateSent}, provider_message_id = $3, last_error = '', updated_at = now()
        WHERE organization_id = $1 AND id = $2 AND kind = {OutboundJobKindSend}
        RETURNING message_id, part;
        """;

    // $5 false records the provider ids of the attachment part without marking the message delivered (its text part is still to come).
    internal const string MarkMessageSent = $"""
        UPDATE omni_message AS m
        SET delivery_state = CASE WHEN $5 THEN {DeliveryStateSent} ELSE m.delivery_state END,
            provider_cli_message_id = COALESCE(NULLIF($4, ''), m.provider_cli_message_id),
            provider_message_id = CASE
                WHEN EXISTS (
                    SELECT 1
                    FROM omni_message AS o
                    WHERE o.organization_id = $1
                      AND o.conversation_id = m.conversation_id
                      AND o.provider_message_id = $3)
                THEN m.provider_message_id
                ELSE $3
            END
        WHERE m.organization_id = $1 AND m.id = $2;
        """;

    // A failure may only be reported for a job that is still claimed; a Sent, Failed or requeued job is left untouched.
    internal const string FailOutboundJob = $"""
        UPDATE omni_outbound_job
        SET state = CASE WHEN $4::timestamptz IS NULL THEN {OutboundJobStateFailed} ELSE {OutboundJobStatePending} END,
            last_error = $3,
            due_at = COALESCE($4::timestamptz, due_at),
            claimed_at = NULL,
            send_started_at = NULL,
            updated_at = now()
        WHERE organization_id = $1 AND id = $2 AND state = {OutboundJobStateSending}
        RETURNING message_id, state, kind, part;
        """;

    // Batched permanent failure of claimed jobs; same guard as FailOutboundJob, one statement for the whole id list.
    internal const string FailOutboundJobs = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStateFailed},
            last_error = $3,
            claimed_at = NULL,
            send_started_at = NULL,
            updated_at = now()
        WHERE organization_id = $1 AND id = ANY($2) AND state = {OutboundJobStateSending}
        RETURNING message_id, kind, part;
        """;

    internal const string MarkOutboundSendStarted = $"""
        UPDATE omni_outbound_job
        SET send_started_at = now(), updated_at = now()
        WHERE organization_id = $1 AND id = $2 AND state = {OutboundJobStateSending} AND send_started_at IS NULL
        RETURNING id;
        """;

    internal const string ReleaseUnstartedOutboundJobs = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStatePending}, claimed_at = NULL, attempts = GREATEST(attempts - 1, 0), updated_at = now()
        WHERE organization_id = $1 AND state = {OutboundJobStateSending} AND send_started_at IS NULL AND id = ANY($2);
        """;

    // $1 organization, $2 channel account, $3 claim lease seconds, $4 send lease seconds, $5 max attempts.
    internal const string RequeueStaleOutboundJobs = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStatePending}, claimed_at = NULL, send_started_at = NULL, due_at = now(), last_error = 'lease_expired', updated_at = now()
        WHERE organization_id = $1 AND channel_account_id = $2 AND state = {OutboundJobStateSending} AND attempts < $5
          AND ((send_started_at IS NULL AND COALESCE(claimed_at, updated_at) <= now() - make_interval(secs => $3))
            OR (send_started_at IS NOT NULL AND kind = {OutboundJobKindReact} AND send_started_at <= now() - make_interval(secs => $4)))
        RETURNING id;
        """;

    // Runs after RequeueStaleOutboundJobs in the same transaction, so only the remainder is left.
    internal const string FailStaleOutboundJobs = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStateFailed},
            last_error = CASE WHEN send_started_at IS NOT NULL THEN 'send_outcome_unknown' ELSE 'claim_expired' END,
            updated_at = now()
        WHERE organization_id = $1 AND channel_account_id = $2 AND state = {OutboundJobStateSending}
          AND ((send_started_at IS NULL AND COALESCE(claimed_at, updated_at) <= now() - make_interval(secs => $3))
            OR (send_started_at IS NOT NULL AND send_started_at <= now() - make_interval(secs => $4)))
        RETURNING message_id, kind, part;
        """;

    // The message turns Sent only once no send job of it is left in another state (the text part completes last).
    internal const string MarkMessageDelivered = $"""
        UPDATE omni_message
        SET delivery_state = {DeliveryStateSent}
        WHERE organization_id = $1 AND id = $2
          AND NOT EXISTS (
              SELECT 1
              FROM omni_outbound_job AS j
              WHERE j.organization_id = $1 AND j.message_id = $2 AND j.kind = {OutboundJobKindSend} AND j.state <> {OutboundJobStateSent});
        """;

    // $2 is an array of message ids whose attachment part failed permanently; the still-pending text part can never follow it.
    internal const string FailDependentTextParts = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStateFailed}, last_error = 'previous_part_failed', claimed_at = NULL, send_started_at = NULL, updated_at = now()
        WHERE organization_id = $1 AND message_id = ANY($2) AND kind = {OutboundJobKindSend} AND part = 2
          AND state = {OutboundJobStatePending};
        """;

    // Ids only, the same shape as nx_omni_notify_outbound, so the connector claims the text part now instead of at the next sweep.
    internal const string NotifyPendingTextPart = $"""
        SELECT pg_notify('nx_omni_outbound', organization_id::text || ':' || id::text || ':' || channel_account_id::text)
        FROM omni_outbound_job
        WHERE organization_id = $1 AND message_id = $2 AND kind = {OutboundJobKindSend} AND part = 2
          AND state = {OutboundJobStatePending};
        """;

    // One rule for both permanent-failure statements: a message that already has a Sent send part is PartiallySent, otherwise Failed.
    private const string FailedOrPartiallySent = $"""
        CASE WHEN EXISTS (
            SELECT 1 FROM omni_outbound_job AS j
            WHERE j.organization_id = m.organization_id AND j.message_id = m.id
              AND j.kind = {OutboundJobKindSend} AND j.state = {OutboundJobStateSent})
        THEN {DeliveryStatePartiallySent} ELSE {DeliveryStateFailed} END
        """;

    internal const string MarkMessagesFailed = $"""
        UPDATE omni_message AS m
        SET delivery_state = {FailedOrPartiallySent}
        WHERE m.organization_id = $1 AND m.id = ANY($2) AND m.delivery_state <> {DeliveryStateSent};
        """;

    internal const string ExpireStaleConnectorCommands = $$"""
        UPDATE omni_connector_command
        SET state = {{ConnectorCommandStateExpired}}, result = '{"status":"expired"}'::jsonb, updated_at = now()
        WHERE organization_id = $1 AND channel_kind = $2 AND state IN ({{ConnectorCommandStatePending}}, {{ConnectorCommandStateRunning}})
          AND expires_at <= now() - make_interval(secs => $3)
        RETURNING id;
        """;

    internal const string MarkMessageFailed = $"""
        UPDATE omni_message AS m
        SET delivery_state = {FailedOrPartiallySent}
        WHERE m.organization_id = $1 AND m.id = $2;
        """;

    // ---- Message actions: quote, reaction ----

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

    internal const string GetQuoteDispatch = $"""
        SELECT j.id, c.provider_thread_id, q.provider_message_id, q.provider_cli_message_id,
               CASE WHEN q.direction = {MessageDirectionInbound} THEN COALESCE(q.sender_provider_user_id, c.provider_thread_id) ELSE COALESCE(a.external_account_uid, '') END,
               left(q.body, 200),
               (extract(epoch FROM q.created_at) * 1000)::bigint
        FROM omni_outbound_job AS j
        JOIN omni_message AS m
          ON m.organization_id = j.organization_id AND m.id = j.message_id
        JOIN omni_message AS q
          ON q.organization_id = m.organization_id AND q.id = m.quoted_message_id
        JOIN omni_conversation AS c
          ON c.organization_id = j.organization_id AND c.id = j.conversation_id
        JOIN omni_channel_account AS a
          ON a.organization_id = j.organization_id AND a.id = j.channel_account_id
        WHERE j.organization_id = $1 AND j.id = $2 AND j.kind = {OutboundJobKindSend}
          AND q.direction <> {MessageDirectionInternalNote}
          AND q.provider_message_id IS NOT NULL AND q.provider_cli_message_id IS NOT NULL;
        """;

    internal const string GetActionDispatch = $"""
        SELECT j.id, j.message_id, c.provider_thread_id, m.provider_message_id, m.provider_cli_message_id, j.reaction, c.kind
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

    // $4 = the customer's reaction (otherwise the agents'). A no-op update does not fire the delivery relay.
    internal const string SetReaction = $"""
        UPDATE omni_message
        SET customer_reaction = CASE WHEN $4 THEN $3 ELSE customer_reaction END,
            agent_reaction = CASE WHEN $4 THEN agent_reaction ELSE $3 END
        WHERE organization_id = $1 AND id = $2 AND direction <> {MessageDirectionInternalNote}
          AND (CASE WHEN $4 THEN customer_reaction ELSE agent_reaction END) <> $3
        RETURNING id;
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

    internal const string GetLatestInboundProviderMessageId = $"""
        SELECT provider_message_id
        FROM omni_message
        WHERE organization_id = $1 AND conversation_id = $2 AND direction = {MessageDirectionInbound}
          AND provider_message_id IS NOT NULL AND seq > $3 AND seq <= $4
        ORDER BY seq DESC
        LIMIT 1;
        """;

    // ---- Reads ----

    internal const string GetConversation = $"""
        SELECT {ConversationColumns}
        FROM omni_conversation
        WHERE organization_id = $1 AND id = $2;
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

    // The lowest-seq stored row of a conversation, read under the conversation lock to place an inbound row.
    internal const string GetFirstStoredMessageEdge = """
        SELECT seq, created_at
        FROM omni_message
        WHERE organization_id = $1 AND conversation_id = $2
        ORDER BY seq
        LIMIT 1;
        """;

    // ---- Member inbox, read position, assignment, state ----

    // Column order matches OmnichannelDataReaderMapper.ReadSummaryAsync (23 = kind, 24 = group member count, 25 = pinned, 26 = muted until, 27 = manual unread, 28 = channel kind, 29 = change cursor).
    // The unread count is capped at 100 like SyncRooms: clients show anything above 99 as "99+".
    private const string SummaryColumns = $"""
        SELECT c.organization_id, c.id, c.channel_account_id, c.contact_id, c.provider_thread_id, c.state, c.last_seq,
               c.last_message_at, c.last_inbound_at, c.assignee_member_ids, c.created_at, c.updated_at,
               ct.display_name, ct.avatar_object_id,
               COALESCE(r.last_read_seq, 0),
               (SELECT COUNT(*)::int
                FROM (SELECT 1
                      FROM omni_message AS um
                      WHERE um.organization_id = c.organization_id
                        AND um.conversation_id = c.id
                        AND um.direction = {MessageDirectionInbound}
                        AND um.seq > COALESCE(r.last_read_seq, 0)
                      LIMIT 100) AS unread_sub),
               COALESCE((SELECT CASE WHEN pm.recalled_at IS NULL THEN left(pm.body, 120) ELSE '' END
                         FROM omni_message AS pm
                         WHERE pm.organization_id = c.organization_id
                           AND pm.conversation_id = c.id
                           AND pm.direction <> {MessageDirectionInternalNote}
                         ORDER BY pm.seq DESC
                         LIMIT 1), ''),
               c.waiting_since, c.previous_assignee_member_ids, c.escalation_count::int,
               tg.tag_ids, ct.phone_digits <> '', c.last_outbound_at, c.kind, c.group_member_count,
               COALESCE(mk.pinned, false), mk.muted_until, COALESCE(mk.manual_unread, false),
               a.channel_kind,
               (SELECT COALESCE(max(mm.mod_seq), 0) FROM omni_message_change AS mm
                 WHERE mm.organization_id = c.organization_id AND mm.conversation_id = c.id)
        """;

    // Joins onto a source aliased c that holds omni_conversation rows.
    private const string SummaryJoins = """
        CROSS JOIN LATERAL (
            SELECT COALESCE(array_agg(t.tag_id ORDER BY t.tag_id), ARRAY[]::uuid[]) AS tag_ids
            FROM omni_conversation_tag AS t
            WHERE t.organization_id = c.organization_id AND t.conversation_id = c.id
        ) AS tg
        JOIN omni_contact AS ct
          ON ct.organization_id = c.organization_id AND ct.id = c.contact_id
        JOIN omni_channel_account AS a
          ON a.organization_id = c.organization_id AND a.id = c.channel_account_id
        LEFT JOIN omni_conversation_read AS r
          ON r.organization_id = c.organization_id AND r.conversation_id = c.id AND r.member_id = $2
        LEFT JOIN omni_conversation_marker AS mk
          ON mk.organization_id = c.organization_id AND mk.conversation_id = c.id
        """;

    // $4 = apply the inbox visibility mode (callers without the assign permission). The page is chosen first, along
    // ix_omni_conversation_inbox, so tags, preview and counts are read only for the rows of the page.
    internal const string ListConversationsForMember = $"""
        {SummaryColumns}
        FROM (
            SELECT c.*
            FROM omni_conversation AS c
            LEFT JOIN omni_routing_settings AS rs
              ON rs.organization_id = c.organization_id AND rs.channel_account_id = c.channel_account_id
            WHERE c.organization_id = $1
              AND (NOT $4
                   OR COALESCE(rs.visibility, {VisibilityModeAll}) = {VisibilityModeAll}
                   OR c.assignee_member_ids @> ARRAY[$2]::uuid[]
                   OR (COALESCE(rs.visibility, {VisibilityModeAll}) = {VisibilityModeAssignedAndUnassigned} AND cardinality(c.assignee_member_ids) = 0))
            ORDER BY c.last_message_at DESC NULLS LAST, c.id
            LIMIT $3
        ) AS c
        {SummaryJoins}
        ORDER BY c.last_message_at DESC NULLS LAST, c.id;
        """;

    internal const string GetConversationSummary = $"""
        {SummaryColumns}
        FROM omni_conversation AS c
        {SummaryJoins}
        WHERE c.organization_id = $1 AND c.id = $3;
        """;

    internal const string MarkConversationRead = """
        INSERT INTO omni_conversation_read (organization_id, conversation_id, member_id, last_read_seq, updated_at)
        SELECT c.organization_id, c.id, $3, GREATEST(0, LEAST($4, c.last_seq)), now()
        FROM omni_conversation AS c
        WHERE c.organization_id = $1 AND c.id = $2
        ON CONFLICT (organization_id, conversation_id, member_id) DO UPDATE
            SET last_read_seq = GREATEST(omni_conversation_read.last_read_seq, EXCLUDED.last_read_seq),
                updated_at = now()
        RETURNING last_read_seq;
        """;

    internal const string SetConversationAssignees = """
        UPDATE omni_conversation
        SET previous_assignee_member_ids = CASE
                WHEN cardinality(assignee_member_ids) > 0 THEN assignee_member_ids
                ELSE previous_assignee_member_ids END,
            assignee_member_ids = $3,
            updated_at = $4
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string GetMessageBySeq = $"""
        SELECT {MessageColumns}
        FROM omni_message
        WHERE organization_id = $1 AND conversation_id = $2 AND seq = $3;
        """;

    // ---- Connector commands ----

    internal const string InsertConnectorCommand = """
        INSERT INTO omni_connector_command (
            organization_id, id, channel_kind, channel_account_id, kind, state, requested_by_member_id, result,
            created_at, updated_at, expires_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8::jsonb, $9, $9, $10);
        """;

    internal const string ClaimConnectorCommands = $"""
        UPDATE omni_connector_command AS k
        SET state = {ConnectorCommandStateRunning}, updated_at = now()
        WHERE k.organization_id = $1
          AND k.id IN (
              SELECT c.id
              FROM omni_connector_command AS c
              WHERE c.organization_id = $1
                AND c.channel_kind = $2
                AND c.state = {ConnectorCommandStatePending}
                AND c.expires_at > now()
              ORDER BY c.created_at, c.id
              LIMIT $3
              FOR UPDATE SKIP LOCKED)
        RETURNING k.organization_id, k.id, k.channel_kind, k.channel_account_id, k.kind, k.state,
                  k.requested_by_member_id, k.result::text, k.created_at, k.updated_at, k.expires_at;
        """;

    internal const string UpdateConnectorCommand = """
        UPDATE omni_connector_command
        SET state = $3, result = $4::jsonb, updated_at = now()
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string GetConnectorCommand = $"""
        SELECT {CommandColumns}
        FROM omni_connector_command
        WHERE organization_id = $1 AND id = $2;
        """;
}
