// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.DataSubjects;

/// <summary>Hand-written SQL for the data-subject request queue. Every statement carries <c>organization_id</c> (forced RLS also applies).</summary>
internal static class DataSubjectSql
{
    private const string Columns =
        "organization_id, id, kind, subject_member_id, subject_contact_id, status, phase, requested_by, requested_at, due_at, "
        + "attempts, next_attempt_at, locked_until, started_at, completed_at, expires_at, result_object_id, result_size_bytes, "
        + "failure_code, message_count";

    // The organization table is global (no organization_id column); only the hold flag of the caller's own organization is read.
    internal const string GetOrganizationLegalHold = """
        SELECT legal_hold FROM organization WHERE id = $1;
        """;

    internal const string GetMemberErased = """
        SELECT erased_at IS NOT NULL
        FROM member
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string GetContactErased = """
        SELECT erased_at IS NOT NULL
        FROM omni_contact
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string InsertRequest = $"""
        INSERT INTO data_subject_request (
            organization_id, id, kind, subject_member_id, subject_contact_id, status, phase, requested_by,
            requested_at, due_at, attempts, next_attempt_at)
        VALUES ($1, $2, $3, $4, $5, $6, 0, $7, $8, $9, 0, $10)
        ON CONFLICT (organization_id, kind, (COALESCE(subject_member_id, subject_contact_id)))
            WHERE status IN ({DataSubjectRequestStatusQueued}, {DataSubjectRequestStatusRunning})
        DO NOTHING
        RETURNING id;
        """;

    internal const string GetActiveRequestId = $"""
        SELECT id
        FROM data_subject_request
        WHERE organization_id = $1 AND kind = $2 AND COALESCE(subject_member_id, subject_contact_id) = $3
          AND status IN ({DataSubjectRequestStatusQueued}, {DataSubjectRequestStatusRunning})
        LIMIT 1;
        """;

    internal const string GetRequest = $"""
        SELECT {Columns}
        FROM data_subject_request
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string ListRequests = $"""
        SELECT {Columns}
        FROM data_subject_request
        WHERE organization_id = $1
          AND ($2::uuid IS NULL OR (requested_at, id) < (
                SELECT requested_at, id FROM data_subject_request WHERE organization_id = $1 AND id = $2))
        ORDER BY requested_at DESC, id DESC
        LIMIT $3;
        """;

    // $2 now, $3 lease expiry. One statement claims the next due request (a crashed worker's expired lease is reclaimed).
    internal const string ClaimNextRequest = $"""
        UPDATE data_subject_request
        SET status = {DataSubjectRequestStatusRunning},
            locked_until = $3,
            attempts = attempts + 1,
            started_at = COALESCE(started_at, $2)
        WHERE organization_id = $1 AND id = (
            SELECT id
            FROM data_subject_request
            WHERE organization_id = $1
              AND ((status = {DataSubjectRequestStatusQueued} AND next_attempt_at <= $2)
                   OR (status = {DataSubjectRequestStatusRunning} AND locked_until < $2))
            ORDER BY due_at, id
            FOR UPDATE SKIP LOCKED
            LIMIT 1)
        RETURNING {Columns};
        """;

    internal const string LockRequestStatus = """
        SELECT status, phase
        FROM data_subject_request
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    internal const string SaveRequest = """
        UPDATE data_subject_request
        SET status = $3, phase = $4, attempts = $5, next_attempt_at = $6, locked_until = $7, completed_at = $8,
            expires_at = $9, result_object_id = $10, result_size_bytes = $11, failure_code = $12, message_count = $13
        WHERE organization_id = $1 AND id = $2;
        """;

    // ---- Export reads ----

    internal const string GetExportProfile = """
        SELECT m.id, m.display_name, m.email_normalized, m.phone_number, m.bio_description, m.gender,
               m.birth_day, m.birth_month, m.birth_year, m.status,
               COALESCE((SELECT array_agg(r.slug ORDER BY r.slug)
                         FROM member_role mr
                         JOIN organization_role r ON r.organization_id = mr.organization_id AND r.id = mr.role_id
                         WHERE mr.organization_id = $1 AND mr.member_id = m.id), '{}'::text[]),
               m.created_at, m.last_seen_at, m.avatar_object_id, m.cover_object_id, m.erased_at
        FROM member m
        WHERE m.organization_id = $1 AND m.id = $2;
        """;

    internal const string ListExportMemberships = """
        SELECT rm.room_id, r.kind, rm.role, rm.joined_at, rm.last_read_seq, rm.cleared_before_seq
        FROM room_member rm
        JOIN room r ON r.organization_id = rm.organization_id AND r.id = rm.room_id
        WHERE rm.organization_id = $1 AND rm.member_id = $2
        ORDER BY rm.joined_at, rm.room_id;
        """;

    // Includes recalled and expired rows: the export reports what the controller holds.
    internal const string ListExportMessages = """
        SELECT id, room_id, seq, created_at, edited_at, recalled_at, kind, reply_to_message_id, body, attachment_object_id
        FROM message
        WHERE organization_id = $1 AND sender_id = $2 AND (created_at, id) > ($3::timestamptz, $4::uuid)
        ORDER BY created_at, id
        LIMIT $5;
        """;

    internal const string ListExportAttachments = $"""
        SELECT s.id, s.purpose, s.original_file_name, s.content_type, s.size_bytes, s.created_at, s.committed_at
        FROM storage_object s
        WHERE s.organization_id = $1
          AND s.purpose <> {StorageObjectPurposeDataExport}
          AND (s.uploader_id = $2
               OR s.id IN (SELECT m.attachment_object_id FROM message m
                           WHERE m.organization_id = $1 AND m.sender_id = $2 AND m.attachment_object_id IS NOT NULL))
        ORDER BY s.created_at, s.id;
        """;

    internal const string ListExportAuditEvents = """
        SELECT id, action, created_at, target_kind, target_id, actor_member_id, target_member_id, detail_json::text
        FROM audit_log
        WHERE organization_id = $1 AND (actor_member_id = $2 OR target_member_id = $2)
        ORDER BY created_at, id;
        """;

    internal const string ListExportAcknowledgements = """
        SELECT notice_version, acknowledged_at
        FROM member_privacy_ack
        WHERE organization_id = $1 AND member_id = $2
        ORDER BY notice_version;
        """;

    internal const string ListExportSessions = """
        SELECT id, device_name, created_at, last_seen_at, revoked_at, revoke_reason
        FROM device_session
        WHERE organization_id = $1 AND member_id = $2
        ORDER BY created_at, id;
        """;

    // ---- Export object and expiry ----

    internal const string EnsureExportObject = $"""
        INSERT INTO storage_object (
            organization_id, id, uploader_id, room_id, purpose, object_key,
            original_file_name, content_type, size_bytes, image_width, image_height, status, created_at)
        VALUES ($1, $2, $3, NULL, {StorageObjectPurposeDataExport}, $4, $5, $6, $7, 0, 0, {StorageObjectStatusPending}, $8)
        ON CONFLICT (organization_id, id) DO UPDATE
            SET size_bytes = EXCLUDED.size_bytes, status = {StorageObjectStatusPending}, committed_at = NULL
            WHERE storage_object.purpose = {StorageObjectPurposeDataExport};
        """;

    internal const string CommitExportObject = $"""
        UPDATE storage_object
        SET status = {StorageObjectStatusCommitted}, committed_at = $3
        WHERE organization_id = $1 AND id = $2 AND purpose = {StorageObjectPurposeDataExport};
        """;

    internal const string ListExpiredExports = $"""
        SELECT {Columns}
        FROM data_subject_request
        WHERE organization_id = $1
          AND kind = {DataSubjectRequestKindExport}
          AND status = {DataSubjectRequestStatusCompleted}
          AND expires_at <= $2
        ORDER BY expires_at, id
        LIMIT $3;
        """;

    internal const string QueueObjectDeletion = $"""
        UPDATE storage_object
        SET status = {StorageObjectStatusPendingDelete},
            purge_requested_at = COALESCE(purge_requested_at, $3),
            purge_attempts = CASE WHEN status = {StorageObjectStatusPendingDelete} THEN purge_attempts ELSE 0 END,
            purge_next_attempt_at = COALESCE(purge_next_attempt_at, $3)
        WHERE organization_id = $1 AND id = $2
        RETURNING id;
        """;

    // ---- Member erasure ----

    internal const string LockActiveSessionIds = """
        SELECT id
        FROM device_session
        WHERE organization_id = $1 AND member_id = $2 AND revoked_at IS NULL
        FOR UPDATE;
        """;

    // $3 now. permission_epoch only moves on the first scrub so a re-run changes nothing.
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

    internal const string DeleteMemberNotificationOutbox = """
        DELETE FROM notification_outbox
        WHERE ctid IN (SELECT ctid FROM notification_outbox
                       WHERE organization_id = $1 AND member_id = $2 LIMIT $3);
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

    internal const string ScrubContact = """
        UPDATE omni_contact
        SET display_name = '',
            display_name_override = NULL,
            provider_display_name = '',
            phone = NULL,
            avatar_object_id = NULL,
            avatar_source_hash = NULL,
            updated_at = CASE WHEN erased_at IS NULL THEN $3 ELSE updated_at END,
            erased_at = COALESCE(erased_at, $3)
        WHERE organization_id = $1 AND (id = $2 OR merged_into_id = $2);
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
                attachment_size_bytes = 0
            FROM victims v
            WHERE m.organization_id = $1 AND m.conversation_id = v.conversation_id AND m.seq = v.seq
            RETURNING v.attachment_object_id)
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

    // ---- Organization unit and room membership removal (lock order: organization unit row, then room row) ----

    internal const string LockMemberOrganizationUnits = """
        SELECT u.id, u.room_id
        FROM org_unit u
        JOIN org_unit_member m ON m.organization_id = u.organization_id AND m.unit_id = u.id
        WHERE u.organization_id = $1 AND m.member_id = $2
        ORDER BY u.id
        FOR UPDATE OF u;
        """;

    internal const string DeleteMemberOrganizationUnitAssignments = """
        DELETE FROM org_unit_member
        WHERE organization_id = $1 AND member_id = $2;
        """;

    internal const string ListMemberRoomIdsBatch = """
        SELECT room_id
        FROM room_member
        WHERE organization_id = $1 AND member_id = $2
        ORDER BY room_id
        LIMIT $3;
        """;

    internal const string LockRooms = """
        SELECT id
        FROM room
        WHERE organization_id = $1 AND id = ANY($2::uuid[])
        ORDER BY id
        FOR UPDATE;
        """;

    internal const string DeleteMemberRoomMemberships = """
        DELETE FROM room_member
        WHERE organization_id = $1 AND member_id = $2 AND room_id = ANY($3::uuid[]);
        """;

    internal const string RecountRoomMemberCounts = """
        UPDATE room
        SET member_count = (SELECT count(*)::integer FROM room_member rm WHERE rm.organization_id = room.organization_id AND rm.room_id = room.id)
        WHERE organization_id = $1 AND id = ANY($2::uuid[]);
        """;
}
