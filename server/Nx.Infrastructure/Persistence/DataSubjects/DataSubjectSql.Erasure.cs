// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.DataSubjects;

/// <summary>Erasure statements of the data-subject request queue.</summary>
internal static partial class DataSubjectSql
{
    // ---- Member erasure ----

    // Id order is the lock order of every statement that changes several device_session rows (DeviceSessionSql).
    internal const string LockActiveSessionIds = """
        SELECT id
        FROM device_session
        WHERE organization_id = $1 AND member_id = $2 AND revoked_at IS NULL
        ORDER BY id
        FOR UPDATE;
        """;

    // $2 member. Only a record whose leaving date is set: its CVs go with the account.
    internal const string LockLeftStaffRecords = """
        SELECT id FROM staff_record
        WHERE organization_id = $1 AND member_id = $2 AND leaving_date IS NOT NULL
        FOR UPDATE;
        """;

    // $3 now. permission_epoch only moves on the first scrub so a re-run changes nothing.
    // The staff record stays with the employer and loses its link ($2 member, $3 now). Once the leaving date is set, the
    // phone, the contact e-mail and the emergency contact go too.
    internal const string UnlinkStaffRecord = """
        UPDATE staff_record
        SET member_id = NULL,
            phone = CASE WHEN leaving_date IS NULL THEN phone ELSE '' END,
            email = CASE WHEN leaving_date IS NULL THEN email ELSE '' END,
            emergency_name = CASE WHEN leaving_date IS NULL THEN emergency_name ELSE '' END,
            emergency_relation = CASE WHEN leaving_date IS NULL THEN emergency_relation ELSE '' END,
            emergency_phone = CASE WHEN leaving_date IS NULL THEN emergency_phone ELSE '' END,
            version = version + 1,
            updated_at = $3
        WHERE organization_id = $1 AND member_id = $2;
        """;

    internal const string ScrubMember = $"""
        UPDATE member
        SET display_name = '',
            email_normalized = NULL,
            password_hash = NULL,
            must_change_password = false,
            status = {MemberStatusDisabled},
            avatar_object_id = NULL,
            cover_object_id = NULL,
            bio_description = '',
            gender = 0,
            birth_day = 0,
            birth_month = 0,
            birth_year = 0,
            phone_number = '',
            allow_stranger_messages = false,
            last_seen_at = NULL,
            permission_epoch = CASE WHEN erased_at IS NULL THEN permission_epoch + 1 ELSE permission_epoch END,
            erased_at = COALESCE(erased_at, $3)
        WHERE organization_id = $1 AND id = $2;
        """;

    // Queues the zip objects of the member's own exports (finished or still being produced; an in-flight export uses the request id
    // as object id) for physical deletion by the retention purge. $3 now.
    internal const string QueueMemberExportObjects = $"""
        UPDATE storage_object s
        SET status = {StorageObjectStatusPendingDelete},
            purge_requested_at = COALESCE(s.purge_requested_at, $3),
            purge_attempts = CASE WHEN s.status = {StorageObjectStatusPendingDelete} THEN s.purge_attempts ELSE 0 END,
            purge_next_attempt_at = COALESCE(s.purge_next_attempt_at, $3)
        WHERE s.organization_id = $1
          AND s.purpose = {StorageObjectPurposeDataExport}
          AND s.id IN (SELECT COALESCE(r.result_object_id, r.id)
                       FROM data_subject_request r
                       WHERE r.organization_id = $1 AND r.kind = {DataSubjectRequestKindExport} AND r.subject_member_id = $2);
        """;

    // Finished exports become Expired; queued or running ones are cancelled (Failed + Cancelled) so no new zip is produced after the scrub.
    internal const string CancelMemberExports = $"""
        UPDATE data_subject_request
        SET status = CASE WHEN status = {DataSubjectRequestStatusCompleted} THEN {DataSubjectRequestStatusExpired} ELSE {DataSubjectRequestStatusFailed} END,
            failure_code = CASE WHEN status IN ({DataSubjectRequestStatusQueued}, {DataSubjectRequestStatusRunning}) THEN {DataSubjectFailureCodeCancelled} ELSE failure_code END,
            locked_until = NULL
        WHERE organization_id = $1 AND kind = {DataSubjectRequestKindExport} AND subject_member_id = $2
          AND status IN ({DataSubjectRequestStatusQueued}, {DataSubjectRequestStatusRunning}, {DataSubjectRequestStatusCompleted});
        """;

    internal const string DeleteMemberLocalDataKeyShare = """
        DELETE FROM local_data_key_share WHERE organization_id = $1 AND member_id = $2;
        """;

    internal const string DeleteMemberRoles = """
        DELETE FROM member_role WHERE organization_id = $1 AND member_id = $2;
        """;

    // $3 now, $4 revoke reason.
    internal const string RevokeMemberSessions = """
        UPDATE device_session
        SET revocation_epoch = CASE WHEN revoked_at IS NULL THEN revocation_epoch + 1 ELSE revocation_epoch END,
            revoked_at = COALESCE(revoked_at, $3),
            revoke_reason = COALESCE(revoke_reason, $4),
            device_name = ''
        WHERE organization_id = $1 AND member_id = $2;
        """;

    internal const string DeleteMemberSessionTokenLookups = """
        DELETE FROM device_session_token_lookup
        WHERE organization_id = $1
          AND session_id IN (SELECT id FROM device_session WHERE organization_id = $1 AND member_id = $2);
        """;

    internal const string DeleteMemberPushDevices = """
        DELETE FROM push_device WHERE organization_id = $1 AND member_id = $2;
        """;

    // ---- The member's own state, in the transaction of the scrub. A re-run finds nothing left. ----

    // The accounts whose distribution the member takes part in, in the order their locks are taken.
    internal const string ListMemberRoutingAccounts = """
        SELECT channel_account_id FROM omni_routing_agent WHERE organization_id = $1 AND member_id = $2
        UNION
        SELECT channel_account_id FROM omni_routing_cycle WHERE organization_id = $1 AND member_id = $2
        ORDER BY channel_account_id;
        """;

    internal const string DeleteMemberRoutingAgents = """
        DELETE FROM omni_routing_agent WHERE organization_id = $1 AND member_id = $2;
        """;

    // The slots of the others keep their place, so the next one in turn stays the next one.
    internal const string DeleteMemberRoutingCycleSlots = """
        DELETE FROM omni_routing_cycle WHERE organization_id = $1 AND member_id = $2;
        """;

    internal const string DeleteMemberAgentStatus = """
        DELETE FROM omni_agent_status WHERE organization_id = $1 AND member_id = $2;
        """;

    internal const string DeleteMemberHiddenMessages = """
        DELETE FROM message_hidden WHERE organization_id = $1 AND member_id = $2;
        """;

    internal const string DeleteMemberConversationReads = """
        DELETE FROM omni_conversation_read WHERE organization_id = $1 AND member_id = $2;
        """;

    // The membership stays. What the member chose about the room goes back to its default; role, read position, history
    // floor and mention count are not choices: the order of the room and the purge of cleared history read them.
    internal const string ResetMemberRoomSettings = """
        UPDATE room_member
        SET muted_until = NULL, notify_level = 0, is_pinned = false, pinned_at = NULL, is_hidden = false
        WHERE organization_id = $1 AND member_id = $2
          AND (muted_until IS NOT NULL OR notify_level <> 0 OR is_pinned OR pinned_at IS NOT NULL OR is_hidden);
        """;

    // $3 batch size. One statement per table; the store spends a shared budget across them.
    internal const string DeleteMemberFriendships = """
        DELETE FROM friendship
        WHERE ctid IN (SELECT ctid FROM friendship
                       WHERE organization_id = $1 AND (member_low_id = $2 OR member_high_id = $2) LIMIT $3);
        """;

    internal const string DeleteMemberFriendRequests = """
        DELETE FROM friend_request
        WHERE ctid IN (SELECT ctid FROM friend_request
                       WHERE organization_id = $1 AND (sender_id = $2 OR recipient_id = $2) LIMIT $3);
        """;

    internal const string DeleteMemberRoomInvitations = """
        DELETE FROM room_invitation
        WHERE ctid IN (SELECT ctid FROM room_invitation
                       WHERE organization_id = $1 AND (inviter_id = $2 OR invitee_id = $2) LIMIT $3);
        """;

    internal const string DeleteMemberConversationLabels = """
        DELETE FROM conversation_label
        WHERE ctid IN (SELECT ctid FROM conversation_label
                       WHERE organization_id = $1 AND member_id = $2 LIMIT $3);
        """;

    internal const string DeleteMemberAnnouncementReceipts = """
        DELETE FROM announcement_receipt
        WHERE organization_id = $1 AND ctid IN (SELECT ctid FROM announcement_receipt
                       WHERE organization_id = $1 AND member_id = $2 LIMIT $3);
        """;

    internal const string DeleteMemberNotificationOutbox = """
        DELETE FROM notification_outbox
        WHERE ctid IN (SELECT ctid FROM notification_outbox
                       WHERE organization_id = $1 AND member_id = $2 LIMIT $3);
        """;

    // $3 batch size. Personal replies only; organization-wide ones belong to the organization.
    internal const string DeleteMemberQuickReplies = $"""
        DELETE FROM omni_quick_reply
        WHERE organization_id = $1
          AND id IN (SELECT id FROM omni_quick_reply
                     WHERE organization_id = $1 AND scope = {QuickReplyScopePersonal} AND owner_member_id = $2
                     LIMIT $3)
        RETURNING attachment_object_ids;
        """;

    // Avatar and cover only; chat attachments (purpose 4) are never touched.
    internal const string QueueMemberProfileObjects = $"""
        UPDATE storage_object
        SET status = {StorageObjectStatusPendingDelete},
            purge_requested_at = COALESCE(purge_requested_at, $3),
            purge_attempts = 0,
            purge_next_attempt_at = COALESCE(purge_next_attempt_at, $3)
        WHERE organization_id = $1
          AND uploader_id = $2
          AND purpose IN ({StorageObjectPurposeUserAvatar}, {StorageObjectPurposeUserCover})
          AND status IN ({StorageObjectStatusPending}, {StorageObjectStatusCommitted});
        """;

    // ---- Contact erasure ----

    internal const string ListContactAvatarObjects = """
        SELECT avatar_object_id
        FROM omni_contact
        WHERE organization_id = $1 AND (id = $2 OR merged_into_id = $2) AND avatar_object_id IS NOT NULL;
        """;

    // Every contact that is the same customer as $2: the one it was merged into (or itself) and all merged into that one.
    // An export of any of them can hold what $2 wrote, also when the erasure names a contact that was merged away.
    private const string ContactMergeFamily = """
        SELECT f.id
        FROM omni_contact f,
             (SELECT COALESCE(merged_into_id, id) AS id FROM omni_contact WHERE organization_id = $1 AND id = $2) root
        WHERE f.organization_id = $1 AND (f.id = root.id OR f.merged_into_id = root.id)
        """;

    // The zip objects of the exports of this customer, for physical deletion. $3 now.
    internal const string QueueContactExportObjects = $"""
        UPDATE storage_object s
        SET status = {StorageObjectStatusPendingDelete},
            purge_requested_at = COALESCE(s.purge_requested_at, $3),
            purge_attempts = CASE WHEN s.status = {StorageObjectStatusPendingDelete} THEN s.purge_attempts ELSE 0 END,
            purge_next_attempt_at = COALESCE(s.purge_next_attempt_at, $3)
        WHERE s.organization_id = $1
          AND s.purpose = {StorageObjectPurposeDataExport}
          AND s.id IN (SELECT COALESCE(r.result_object_id, r.id)
                       FROM data_subject_request r
                       WHERE r.organization_id = $1 AND r.kind = {DataSubjectRequestKindContactExport}
                         AND r.subject_contact_id IN ({ContactMergeFamily}));
        """;

    internal const string CancelContactExports = $"""
        UPDATE data_subject_request
        SET status = CASE WHEN status = {DataSubjectRequestStatusCompleted} THEN {DataSubjectRequestStatusExpired} ELSE {DataSubjectRequestStatusFailed} END,
            failure_code = CASE WHEN status IN ({DataSubjectRequestStatusQueued}, {DataSubjectRequestStatusRunning}) THEN {DataSubjectFailureCodeCancelled} ELSE failure_code END,
            locked_until = NULL
        WHERE organization_id = $1 AND kind = {DataSubjectRequestKindContactExport}
          AND subject_contact_id IN ({ContactMergeFamily})
          AND status IN ({DataSubjectRequestStatusQueued}, {DataSubjectRequestStatusRunning}, {DataSubjectRequestStatusCompleted});
        """;

    internal const string ScrubContact = """
        UPDATE omni_contact
        SET display_name = '',
            display_name_override = NULL,
            provider_display_name = '',
            phone = NULL,
            avatar_object_id = NULL,
            avatar_source_hash = NULL,
            birth_day = 0,
            birth_month = 0,
            birth_year = 0,
            email = '',
            gender = 0,
            details_version = details_version + 1,
            updated_at = CASE WHEN erased_at IS NULL THEN $3 ELSE updated_at END,
            erased_at = COALESCE(erased_at, $3)
        WHERE organization_id = $1 AND (id = $2 OR merged_into_id = $2);
        """;

    // The need is what the customer said; the step, the amount, the outcome and the times stay for the figures. The version
    // moves so that a form opened before the erasure cannot write the need back.
    internal const string ScrubContactDeals = """
        UPDATE omni_deal
        SET need = '', version = version + 1
        WHERE organization_id = $1
          AND contact_id IN (SELECT id FROM omni_contact WHERE organization_id = $1 AND (id = $2 OR merged_into_id = $2))
          AND need <> '';
        """;

    // Provider user ids and thread ids of the contact (and contacts merged into it) that are not yet tombstoned; read before they are replaced.
    internal const string ListContactProviderIds = """
        SELECT i.provider_user_id
        FROM omni_channel_identity i
        WHERE i.organization_id = $1
          AND i.contact_id IN (SELECT id FROM omni_contact WHERE organization_id = $1 AND (id = $2 OR merged_into_id = $2))
          AND i.provider_user_id NOT LIKE 'erased:%'
        UNION
        SELECT c.provider_thread_id
        FROM omni_conversation c
        WHERE c.organization_id = $1
          AND c.contact_id IN (SELECT id FROM omni_contact WHERE organization_id = $1 AND (id = $2 OR merged_into_id = $2))
          AND c.provider_thread_id NOT LIKE 'erased:%';
        """;

    // Rows and provider_event_key stay so webhook retries keep deduping; only the payload (PSIDs, text, URLs) is emptied.
    // Unprocessed events are left alone (the worker still needs them); the 24 hour redactor empties them after processing.
    internal const string RedactContactInboundEvents = """
        UPDATE omni_inbound_event e
        SET payload = '{}'::jsonb
        WHERE e.organization_id = $1
          AND (e.processed_at IS NOT NULL OR e.dead_lettered_at IS NOT NULL)
          AND e.payload <> '{}'::jsonb
          AND EXISTS (SELECT 1 FROM unnest($2::text[]) p WHERE p <> '' AND strpos(e.payload::text, p) > 0);
        """;

    // Taken first by the transaction that scrubs the threads: id order, the order of a contact merge and of tag writes.
    internal const string LockContactConversations = """
        SELECT id
        FROM omni_conversation
        WHERE organization_id = $1
          AND contact_id IN (SELECT id FROM omni_contact WHERE organization_id = $1 AND (id = $2 OR merged_into_id = $2))
        ORDER BY id
        FOR UPDATE;
        """;

    // Taken after the conversation lock: the contact and those merged into it, in the id order of a merge.
    internal const string LockContactRows = """
        SELECT id
        FROM omni_contact
        WHERE organization_id = $1 AND (id = $2 OR merged_into_id = $2)
        ORDER BY id
        FOR NO KEY UPDATE;
        """;

    // Read after the contact lock: no merge and no inbound message can add a conversation to these contacts any more.
    internal const string ListContactConversationIds = """
        SELECT id
        FROM omni_conversation
        WHERE organization_id = $1
          AND contact_id IN (SELECT id FROM omni_contact WHERE organization_id = $1 AND (id = $2 OR merged_into_id = $2));
        """;

    // The thread id is replaced (not nulled) because of the unique index; a later inbound on the same thread then opens a fresh conversation.
    internal const string ScrubContactConversationThreads = """
        UPDATE omni_conversation
        SET provider_thread_id = 'erased:' || id::text
        WHERE organization_id = $1
          AND contact_id IN (SELECT id FROM omni_contact WHERE organization_id = $1 AND (id = $2 OR merged_into_id = $2))
          AND provider_thread_id NOT LIKE 'erased:%';
        """;

    // The provider id is replaced (not nulled) because of the unique index; a later inbound from the same customer creates a fresh contact.
    internal const string ScrubContactIdentities = """
        UPDATE omni_channel_identity
        SET display_name = '',
            avatar_url = NULL,
            provider_user_id = 'erased:' || id::text
        WHERE organization_id = $1
          AND contact_id IN (SELECT id FROM omni_contact WHERE organization_id = $1 AND (id = $2 OR merged_into_id = $2));
        """;

    // $3 now. The note goes and the open follow-up is cancelled; the rows stay without the customer's data.
    internal const string ScrubContactFollowUps = """
        UPDATE omni_follow_up
        SET note = '',
            cancelled_at = CASE WHEN done_at IS NULL THEN COALESCE(cancelled_at, $3) ELSE cancelled_at END,
            version = version + 1
        WHERE organization_id = $1
          AND contact_id IN (SELECT id FROM omni_contact WHERE organization_id = $1 AND (id = $2 OR merged_into_id = $2))
          AND (note <> '' OR (done_at IS NULL AND cancelled_at IS NULL));
        """;

    // $3 now. An open card is closed without an answer, so that a command still waiting for it refuses itself.
    internal const string CloseContactFriendInvites = $"""
        UPDATE omni_friend_invite
        SET state = {ChannelFriendInviteStateNoLongerOpen}, note = 0, answer_request_id = NULL,
            closed_at = $3, version = version + 1
        WHERE organization_id = $1
          AND state <= {ChannelFriendInviteStateDeclining}
          AND conversation_id IN (
                SELECT c.id FROM omni_conversation c
                WHERE c.organization_id = $1
                  AND c.contact_id IN (SELECT id FROM omni_contact WHERE organization_id = $1 AND (id = $2 OR merged_into_id = $2)));
        """;

    internal const string ClearContactFriendInviteControlIds = """
        UPDATE omni_friend_invite
        SET control_id = NULL
        WHERE organization_id = $1
          AND control_id IS NOT NULL
          AND conversation_id IN (
                SELECT c.id FROM omni_conversation c
                WHERE c.organization_id = $1
                  AND c.contact_id IN (SELECT id FROM omni_contact WHERE organization_id = $1 AND (id = $2 OR merged_into_id = $2)));
        """;

    internal const string ClearContactStrangerMarks = """
        UPDATE omni_conversation
        SET is_stranger = false
        WHERE organization_id = $1
          AND contact_id IN (SELECT id FROM omni_contact WHERE organization_id = $1 AND (id = $2 OR merged_into_id = $2))
          AND is_stranger;
        """;

    // $2 the contact's provider ids. The ledger rows stay for the limits, without the person.
    internal const string ScrubContactFriendRequests = """
        UPDATE omni_channel_friend_request
        SET provider_user_id = NULL
        WHERE organization_id = $1 AND provider_user_id = ANY($2::text[]);
        """;

    // $2 contact, $3 batch. Notes (direction 3) and outbound messages are never selected.
    internal const string BlankInboundMessages = $"""
        WITH victims AS (
            SELECT m.conversation_id, m.seq, m.attachment_object_id
            FROM omni_message m
            WHERE m.organization_id = $1
              AND m.direction = {MessageDirectionInbound}
              AND m.conversation_id IN (
                    SELECT c.id FROM omni_conversation c
                    WHERE c.organization_id = $1
                      AND c.contact_id IN (SELECT k.id FROM omni_contact k
                                           WHERE k.organization_id = $1 AND (k.id = $2 OR k.merged_into_id = $2)))
              AND (m.body <> '' OR m.attachment_object_id IS NOT NULL OR m.attachment_file_name <> '')
            ORDER BY m.conversation_id, m.seq
            LIMIT $3
            FOR UPDATE),
        blanked AS (
            UPDATE omni_message m
            SET body = '',
                attachment_object_id = NULL,
                attachment_file_name = '',
                attachment_content_type = '',
                attachment_size_bytes = 0,
                attachment_removed_at = NULL,
                attachment_removed_by = NULL
            FROM victims v
            WHERE m.organization_id = $1 AND m.conversation_id = v.conversation_id AND m.seq = v.seq
            RETURNING v.attachment_object_id),
        -- The options of a poll are part of what the message said. The provider poll id stays, so a later vote is still
        -- known and brings nothing back.
        polls AS (
            UPDATE omni_poll p
            SET option_ids = ARRAY[]::bigint[], option_texts = ARRAY[]::text[], option_counts = ARRAY[]::int[], option_chosen = ARRAY[]::boolean[]
            FROM victims v
            WHERE p.organization_id = $1 AND p.conversation_id = v.conversation_id AND p.seq = v.seq AND cardinality(p.option_ids) > 0)
        SELECT attachment_object_id FROM blanked;
        """;

    // Re-hosted customer media (purpose 5) that nothing references any more.
    internal const string QueueUnreferencedOmniMedia = $"""
        UPDATE storage_object s
        SET status = {StorageObjectStatusPendingDelete},
            purge_requested_at = COALESCE(s.purge_requested_at, $3),
            purge_attempts = 0,
            purge_next_attempt_at = COALESCE(s.purge_next_attempt_at, $3)
        WHERE s.organization_id = $1
          AND s.purpose = {StorageObjectPurposeOmniMedia}
          AND s.status IN ({StorageObjectStatusPending}, {StorageObjectStatusCommitted})
          AND s.id = ANY($2::uuid[])
          AND NOT EXISTS (SELECT 1 FROM omni_message o WHERE o.organization_id = $1 AND o.attachment_object_id = s.id)
          AND NOT EXISTS (SELECT 1 FROM omni_contact c WHERE c.organization_id = $1 AND c.avatar_object_id = s.id);
        """;

    internal const string DeleteMemberReactions = """
        DELETE FROM message_reaction
        WHERE organization_id = $1
          AND ctid IN (SELECT ctid FROM message_reaction WHERE organization_id = $1 AND member_id = $2 LIMIT $3);
        """;

    // The options the member wrote stay with their message; only their choices go.
    internal const string DeleteMemberPollVotes = """
        DELETE FROM poll_vote
        WHERE organization_id = $1
          AND ctid IN (SELECT ctid FROM poll_vote WHERE organization_id = $1 AND member_id = $2 LIMIT $3);
        """;
}
