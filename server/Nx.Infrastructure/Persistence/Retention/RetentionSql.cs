// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.Chat.Messages.MessageBlankingSqlColumns;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Retention;

/// <summary>
/// Hand-written SQL of the retention purge. Every statement is scoped by <c>organization_id</c>, skips organizations and rooms under
/// legal hold, and takes its clock as a parameter (never <c>now()</c>). Messages are tombstoned, never deleted, so <c>seq</c>
/// continuity and reply foreign keys stay valid.
/// </summary>
internal static class RetentionSql
{
    internal const string SetStatementTimeout = "SELECT set_config('statement_timeout', '30s', true);";

    internal const string ListOrganizationRetentionState = """
        SELECT id, legal_hold FROM organization ORDER BY id;
        """;

    // What both tombstone statements do with the rows their own "victims" picked.
    private const string TombstoneVictims = $"""
        ), tomb AS (
            UPDATE message t
            SET {BlankedContent},
                attachment_removed_at = NULL,
                attachment_removed_by = NULL
            FROM victims v
            WHERE t.organization_id = $1::uuid AND t.id = v.id
            RETURNING v.attachment_object_id AS attachment_object_id
        ), mentions AS (
            DELETE FROM message_mention mm
            USING victims v
            WHERE mm.organization_id = $1::uuid AND mm.room_id = v.room_id AND mm.seq = v.seq
            RETURNING mm.room_id, mm.member_id
        ), reactions AS (
            DELETE FROM message_reaction mr
            USING victims v
            WHERE mr.organization_id = $1::uuid AND mr.room_id = v.room_id AND mr.message_id = v.id
            RETURNING 1
        ), polls AS (
            DELETE FROM poll p
            USING victims v
            WHERE p.organization_id = $1::uuid AND p.room_id = v.room_id AND p.message_id = v.id
            RETURNING 1
        )
        SELECT t.attachment_object_id, NULL::uuid AS mention_room_id, NULL::uuid AS mention_member_id FROM tomb t
        UNION ALL
        SELECT NULL::uuid, x.room_id, x.member_id FROM mentions x;
        """;

    internal const string TombstoneExpiredMessages = $"""
        WITH victims AS (
            SELECT m.id, m.room_id, m.seq, m.attachment_object_id
            FROM message m
            JOIN room r ON r.organization_id = m.organization_id AND r.id = m.room_id
            WHERE m.organization_id = $1::uuid
              AND m.expires_at <= $2::timestamptz
              AND r.legal_hold = false
              AND (m.body IS NOT NULL OR m.attachment_object_id IS NOT NULL OR m.attachment_removed_at IS NOT NULL)
              AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = m.organization_id AND o.legal_hold)
            ORDER BY m.expires_at, m.id
            LIMIT $3::integer
            FOR UPDATE OF m SKIP LOCKED
        {TombstoneVictims}
        """;

    internal const string TombstoneClearedMessages = $"""
        WITH victims AS (
            SELECT m.id, m.room_id, m.seq, m.attachment_object_id
            FROM message m
            JOIN room r ON r.organization_id = m.organization_id AND r.id = m.room_id
            WHERE m.organization_id = $1::uuid
              AND m.room_id = $2::uuid
              AND m.seq > $3::bigint
              AND m.seq <= $4::bigint
              AND r.legal_hold = false
              AND ($4::bigint <= r.cleared_for_all_seq
                   OR (r.allow_new_member_history = false
                       AND $4::bigint <= (
                           SELECT MIN(rm.cleared_before_seq)
                           FROM room_member rm
                           WHERE rm.organization_id = $1::uuid AND rm.room_id = $2::uuid)))
              AND (m.body IS NOT NULL OR m.attachment_object_id IS NOT NULL OR m.attachment_removed_at IS NOT NULL)
              AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = m.organization_id AND o.legal_hold)
            ORDER BY m.seq
            LIMIT $5::integer
            FOR UPDATE OF m SKIP LOCKED
        {TombstoneVictims}
        """;

    // Runs as a second statement in the tombstone transaction so the NOT EXISTS checks already see the cleared message rows.
    internal const string QueueUnreferencedChatAttachments = $"""
        UPDATE storage_object s
        SET status = {StorageObjectStatusPendingDelete},
            purge_requested_at = $3::timestamptz,
            purge_attempts = 0,
            purge_next_attempt_at = $3::timestamptz
        WHERE s.organization_id = $1::uuid
          AND s.purpose = {StorageObjectPurposeChatAttachment}
          AND s.status = {StorageObjectStatusCommitted}
          AND s.id = ANY($2::uuid[])
          AND NOT EXISTS (SELECT 1 FROM message x WHERE x.organization_id = $1::uuid AND x.attachment_object_id = s.id)
          AND NOT EXISTS (SELECT 1 FROM omni_message o WHERE o.organization_id = $1::uuid AND o.attachment_object_id = s.id);
        """;

    // Same shape as MessageMutationSql.LockMentionTargets but never waits: a pair locked by a concurrent send or MarkRoomRead is skipped and healed by the
    // next MarkRoomRead (a full recompute).
    internal const string LockMentionTargetsSkipLocked = """
        SELECT rm.room_id, rm.member_id
        FROM room_member rm
        JOIN unnest($2::uuid[], $3::uuid[]) AS t(room_id, member_id)
          ON rm.room_id = t.room_id AND rm.member_id = t.member_id
        WHERE rm.organization_id = $1
        ORDER BY rm.room_id, rm.member_id
        FOR UPDATE OF rm SKIP LOCKED;
        """;

    // One predicate for recall and purge.
    internal const string RecomputeMentionCounts = Chat.Messages.MessageMutationSql.RecomputeMentionCounts;

    // Promotes Recalled chat attachments and customer media whose grace has passed to the PendingDelete queue; the existing delete step then removes the blob and the
    // row only after IStoredObjectClient confirms. $2 = recalled-before cutoff, $3 = now, $4 = limit.
    internal const string QueueRecalledChatAttachments = $"""
        WITH due AS (
            SELECT s.id
            FROM storage_object s
            WHERE s.organization_id = $1::uuid
              AND s.purpose IN ({StorageObjectPurposeChatAttachment}, {StorageObjectPurposeOmniMedia})
              AND s.status = {StorageObjectStatusRecalled}
              AND COALESCE(s.purge_requested_at, '-infinity'::timestamptz) <= $2::timestamptz
              AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = s.organization_id AND o.legal_hold)
              AND (s.room_id IS NULL OR NOT EXISTS (
                      SELECT 1 FROM room r WHERE r.organization_id = s.organization_id AND r.id = s.room_id AND r.legal_hold))
              AND NOT EXISTS (SELECT 1 FROM message x WHERE x.organization_id = $1::uuid AND x.attachment_object_id = s.id
                                AND x.attachment_removed_at IS NULL)
              AND NOT EXISTS (SELECT 1 FROM omni_message o2 WHERE o2.organization_id = $1::uuid AND o2.attachment_object_id = s.id
                                AND o2.attachment_removed_at IS NULL)
            ORDER BY s.purge_requested_at NULLS FIRST, s.id
            LIMIT $4::integer
            FOR UPDATE OF s SKIP LOCKED
        ),
        queued AS (
            UPDATE storage_object s
            SET status = {StorageObjectStatusPendingDelete},
                purge_requested_at = COALESCE(s.purge_requested_at, $3::timestamptz),
                purge_attempts = 0,
                purge_next_attempt_at = $3::timestamptz
            FROM due d
            WHERE s.organization_id = $1::uuid AND s.id = d.id AND s.status = {StorageObjectStatusRecalled}
            RETURNING s.id
        ),
        -- A message whose file was removed keeps the id until here, so that a device can still drop its copy.
        released AS (
            UPDATE message m
            SET attachment_object_id = NULL
            FROM queued q
            WHERE m.organization_id = $1::uuid AND m.attachment_object_id = q.id AND m.attachment_removed_at IS NOT NULL
        )
        SELECT count(*)::integer FROM queued;
        """;

    // "Nothing in this list holds the object", for a list that no index answers per object. The ids between the two halves are
    // collected by an uncorrelated subquery, which PostgreSQL evaluates once per statement whatever it estimates, and each
    // candidate is looked up in the result. A join over the list is read once per candidate when the statistics were taken
    // before its rows arrived, and NOT IN reads it once per candidate when it does not fit in hash memory.
    private const string NotHeldByAny = "NOT COALESCE((SELECT jsonb_object_agg(h.id, true) FROM (";

    private const string AsListed = ") h(id) WHERE h.id IS NOT NULL), '{}'::jsonb) ? s.id::text";

    // A committed profile picture that nothing shows: no member, room or organization holds its id, whatever its purpose.
    // $2 = committed-before cutoff. The literals match the predicate of ix_storage_object_profile_picture.
    private const string UnusedProfilePicture = $"""
        s.organization_id = $1::uuid
          AND s.status = {StorageObjectStatusCommitted}
          AND s.purpose IN ({StorageObjectPurposeUserAvatar}, {StorageObjectPurposeUserCover}, {StorageObjectPurposeRoomAvatar}, {StorageObjectPurposeOrganizationLogo})
          AND s.committed_at < $2::timestamptz
          AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = s.organization_id AND o.legal_hold)
          AND (s.room_id IS NULL OR NOT EXISTS (
                  SELECT 1 FROM room h WHERE h.organization_id = s.organization_id AND h.id = s.room_id AND h.legal_hold))
          AND {NotHeldByAny}
                  SELECT a.avatar_object_id FROM member a WHERE a.organization_id = $1::uuid
                  UNION ALL
                  SELECT c.cover_object_id FROM member c WHERE c.organization_id = $1::uuid
                  UNION ALL
                  SELECT r.avatar_object_id FROM room r WHERE r.organization_id = $1::uuid
                  UNION ALL
                  SELECT g.logo_object_id FROM organization g WHERE g.id = $1::uuid
              {AsListed}
        """;

    // First statement of the sweep. The limit counts unused rows, so pictures in use never fill a batch. $3 = limit.
    internal const string LockUnusedProfilePictures = $"""
        SELECT s.id
        FROM storage_object s
        WHERE {UnusedProfilePicture}
        ORDER BY s.committed_at, s.id
        LIMIT $3::integer
        FOR UPDATE OF s SKIP LOCKED;
        """;

    // Second statement of the same transaction. It takes a new snapshot, so it sees an assignment that committed before the
    // row was locked. $3 = now, $4 = locked ids.
    internal const string QueueUnusedProfilePictures = $"""
        UPDATE storage_object s
        SET status = {StorageObjectStatusPendingDelete},
            purge_requested_at = $3::timestamptz,
            purge_attempts = 0,
            purge_next_attempt_at = $3::timestamptz
        WHERE s.id = ANY($4::uuid[])
          AND {UnusedProfilePicture};
        """;

    // What the two sweeps of files nothing ever held have in common: a committed object of a window, so that a pass costs what was
    // stored lately and not every file ever kept, of an organization that is not under legal hold. $2 = committed at or after,
    // $3 = committed before.
    private const string CommittedInWindow = $"""
        s.organization_id = $1::uuid
          AND s.status = {StorageObjectStatusCommitted}
          AND s.committed_at >= $2::timestamptz
          AND s.committed_at < $3::timestamptz
          AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = s.organization_id AND o.legal_hold)
        """;

    // A chat file that was uploaded and never stored anywhere: no message, outbound message or quick reply holds it.
    // The literals match the predicate of ix_storage_object_chat_attachment.
    private const string UnsentChatAttachment = $"""
        {CommittedInWindow}
          AND s.purpose = {StorageObjectPurposeChatAttachment}
          AND (s.room_id IS NULL OR NOT EXISTS (
                  SELECT 1 FROM room h WHERE h.organization_id = s.organization_id AND h.id = s.room_id AND h.legal_hold))
          AND NOT EXISTS (SELECT 1 FROM message x WHERE x.organization_id = $1::uuid AND x.attachment_object_id = s.id)
          AND NOT EXISTS (SELECT 1 FROM omni_message m WHERE m.organization_id = $1::uuid AND m.attachment_object_id = s.id)
          AND {NotHeldByAny}
                  SELECT unnest(q.attachment_object_ids) FROM omni_quick_reply q WHERE q.organization_id = $1::uuid
              {AsListed}
        """;

    // A copy of a customer's media that no message or contact picture holds and no unprocessed inbound event names. The event
    // ids are read at any depth and only those that are strings are listed, so a payload of another shape neither fails the
    // statement nor loses an id. The two branches are the predicates of ix_omni_inbound_event_claimable and ix_omni_inbound_event_dead.
    // The literals of the object match the predicate of ix_storage_object_omni_media.
    private const string UnheldCustomerMedia = $$"""
        {{CommittedInWindow}}
          AND s.purpose = {{StorageObjectPurposeOmniMedia}}
          AND NOT EXISTS (SELECT 1 FROM omni_message m WHERE m.organization_id = $1::uuid AND m.attachment_object_id = s.id)
          AND NOT EXISTS (SELECT 1 FROM omni_contact c WHERE c.organization_id = $1::uuid AND c.avatar_object_id = s.id)
          AND {{NotHeldByAny}}
                  SELECT v.id #>> '{}'
                  FROM (
                      SELECT jsonb_path_query(e.payload, 'lax $.**.objectId') AS id
                      FROM omni_inbound_event e
                      WHERE e.organization_id = $1::uuid AND e.processed_at IS NULL AND e.dead_lettered_at IS NULL
                      UNION ALL
                      SELECT jsonb_path_query(d.payload, 'lax $.**.objectId')
                      FROM omni_inbound_event d
                      WHERE d.organization_id = $1::uuid AND d.processed_at IS NULL AND d.dead_lettered_at IS NOT NULL) v
                  WHERE jsonb_typeof(v.id) = 'string'
              {{AsListed}}
        """;

    // First statement of a window sweep. The limit counts unheld files. $4 = limit.
    internal const string LockUnsentChatAttachments = $"""
        SELECT s.id
        FROM storage_object s
        WHERE {UnsentChatAttachment}
        ORDER BY s.committed_at, s.id
        LIMIT $4::integer
        FOR UPDATE OF s SKIP LOCKED;
        """;

    // Second statement of the same transaction. It takes a new snapshot, so it sees a write that stored the id and committed
    // before the row was locked. $4 = now, $5 = locked ids.
    internal const string QueueUnsentChatAttachments = $"""
        UPDATE storage_object s
        SET status = {StorageObjectStatusPendingDelete},
            purge_requested_at = $4::timestamptz,
            purge_attempts = 0,
            purge_next_attempt_at = $4::timestamptz
        WHERE s.id = ANY($5::uuid[])
          AND {UnsentChatAttachment};
        """;

    // The same two statements over customer media.
    internal const string LockUnheldCustomerMedia = $"""
        SELECT s.id
        FROM storage_object s
        WHERE {UnheldCustomerMedia}
        ORDER BY s.committed_at, s.id
        LIMIT $4::integer
        FOR UPDATE OF s SKIP LOCKED;
        """;

    internal const string QueueUnheldCustomerMedia = $"""
        UPDATE storage_object s
        SET status = {StorageObjectStatusPendingDelete},
            purge_requested_at = $4::timestamptz,
            purge_attempts = 0,
            purge_next_attempt_at = $4::timestamptz
        WHERE s.id = ANY($5::uuid[])
          AND {UnheldCustomerMedia};
        """;

    // What may be erased: what somebody cleared for everybody, and, in a room that does not show its history to new members,
    // what every member has cleared. The history floor is no such mark: adding a member raises it.
    internal const string ListClearedHistoryRooms = """
        SELECT c.id, c.erasable, c.purged_below_seq
        FROM (
            SELECT r.id,
                   r.purged_below_seq,
                   GREATEST(
                       r.cleared_for_all_seq,
                       CASE WHEN r.allow_new_member_history THEN NULL ELSE MIN(rm.cleared_before_seq) END) AS erasable
            FROM room r
            LEFT JOIN room_member rm ON rm.organization_id = r.organization_id AND rm.room_id = r.id
            WHERE r.organization_id = $1::uuid
              AND r.legal_hold = false
              AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = r.organization_id AND o.legal_hold)
            GROUP BY r.organization_id, r.id, r.purged_below_seq, r.allow_new_member_history, r.cleared_for_all_seq
        ) c
        WHERE c.erasable > c.purged_below_seq
        ORDER BY c.id
        LIMIT $2::integer;
        """;

    // Advances only up to the lowest still-readable seq in the range. A row skipped by SKIP LOCKED keeps its body, and this plain
    // read (not blocked by row locks) sees it, so the watermark never passes a message that was not tombstoned.
    internal const string AdvanceRoomPurgeWatermark = """
        UPDATE room r
        SET purged_below_seq = GREATEST(
            r.purged_below_seq,
            LEAST(
                $3::bigint,
                COALESCE(
                    (SELECT MIN(m.seq) - 1
                     FROM message m
                     WHERE m.organization_id = $1::uuid
                       AND m.room_id = $2::uuid
                       AND m.seq > r.purged_below_seq
                       AND m.seq <= $3::bigint
                       AND (m.body IS NOT NULL OR m.attachment_object_id IS NOT NULL OR m.attachment_removed_at IS NOT NULL)),
                    $3::bigint)))
        WHERE r.organization_id = $1::uuid AND r.id = $2::uuid;
        """;

    internal const string PurgeAuditLog = """
        SELECT nx_purge_audit_log($1::uuid, $2::timestamptz, $3::timestamptz, $4::integer);
        """;

    // The customer-care figures of members at work: ended waits and quarter-hour counters past their retention.
    internal const string PurgeCareFigures = """
        WITH waits AS (
            DELETE FROM omni_answered_wait
            WHERE organization_id = $1::uuid
              AND reply_message_id IN (
                    SELECT w.reply_message_id FROM omni_answered_wait w
                    WHERE w.organization_id = $1::uuid AND w.ended_at < $2::timestamptz
                      AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = w.organization_id AND o.legal_hold)
                    LIMIT $3::integer)
            RETURNING 1
        ), counters AS (
            DELETE FROM omni_care_count
            WHERE organization_id = $1::uuid
              AND ctid IN (
                    SELECT c.ctid FROM omni_care_count c
                    WHERE c.organization_id = $1::uuid AND c.bucket_at < $2::timestamptz
                      AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = c.organization_id AND o.legal_hold)
                    LIMIT $3::integer)
            RETURNING 1
        )
        SELECT ((SELECT COUNT(*) FROM waits) + (SELECT COUNT(*) FROM counters))::integer;
        """;

    // Receipts and push rows go with the announcement (ON DELETE CASCADE).
    internal const string PurgeAnnouncements = """
        WITH victims AS MATERIALIZED (
            SELECT a.id
            FROM announcement a
            WHERE a.organization_id = $1::uuid
              AND LEAST(a.ends_at, COALESCE(a.withdrawn_at, a.ends_at)) < $2::timestamptz
              AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = a.organization_id AND o.legal_hold)
            ORDER BY a.ends_at
            LIMIT $3::integer
            FOR UPDATE OF a SKIP LOCKED
        )
        DELETE FROM announcement
        WHERE organization_id = $1::uuid AND id IN (SELECT id FROM victims);
        """;

    // SKIP LOCKED: the purge never waits for a session row, so it cannot deadlock with a revocation or an erasure; a skipped row
    // is purged by a later run. MATERIALIZED makes the locking select run once, so the batch never exceeds $3.
    internal const string PurgeDeviceSessions = """
        WITH victims AS MATERIALIZED (
            SELECT d.id
            FROM device_session d
            WHERE d.organization_id = $1::uuid
              AND ((d.revoked_at IS NOT NULL AND d.revoked_at < $2::timestamptz) OR d.absolute_expires_at < $2::timestamptz)
              AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = d.organization_id AND o.legal_hold)
            ORDER BY d.absolute_expires_at
            LIMIT $3::integer
            FOR UPDATE OF d SKIP LOCKED
        )
        DELETE FROM device_session
        WHERE organization_id = $1::uuid AND id IN (SELECT id FROM victims);
        """;

    // Ages out push outbox rows in any state but sending, and a sending one whose claim is as old: only a push worker that
    // stopped for good leaves such a row, since a running one takes a stale claim back. SKIP LOCKED keeps the purge from waiting for the push worker; MATERIALIZED
    // makes the locking select run once, so the batch never exceeds $3.
    internal const string PurgeNotificationOutbox = $"""
        WITH victims AS MATERIALIZED (
            SELECT n.id
            FROM notification_outbox n
            WHERE n.organization_id = $1::uuid
              AND n.due_at < $2::timestamptz
              AND (n.state <> {PushDeliveryStateSending} OR n.claimed_at < $2::timestamptz)
              AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = n.organization_id AND o.legal_hold)
            ORDER BY n.due_at
            LIMIT $3::integer
            FOR UPDATE OF n SKIP LOCKED
        )
        DELETE FROM notification_outbox d
        USING victims v
        WHERE d.organization_id = $1::uuid AND d.id = v.id;
        """;

    // Ages out connector commands in any state: a connector claims none that has expired. SKIP LOCKED keeps the purge from waiting for
    // a connector or the Host; MATERIALIZED makes the locking select run once, so the batch never exceeds $3.
    internal const string PurgeConnectorCommands = """
        WITH victims AS MATERIALIZED (
            SELECT k.id
            FROM omni_connector_command k
            WHERE k.organization_id = $1::uuid
              AND k.expires_at < $2::timestamptz
              AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = k.organization_id AND o.legal_hold)
            ORDER BY k.expires_at
            LIMIT $3::integer
            FOR UPDATE OF k SKIP LOCKED
        )
        DELETE FROM omni_connector_command d
        USING victims v
        WHERE d.organization_id = $1::uuid AND d.id = v.id;
        """;

    // Ages out the ledger of poll acts. MATERIALIZED as for the commands above.
    internal const string PurgePollActions = """
        WITH victims AS MATERIALIZED (
            SELECT a.id
            FROM omni_poll_action a
            WHERE a.organization_id = $1::uuid
              AND a.created_at < $2::timestamptz
              AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = a.organization_id AND o.legal_hold)
            ORDER BY a.created_at
            LIMIT $3::integer
            FOR UPDATE OF a SKIP LOCKED
        )
        DELETE FROM omni_poll_action d
        USING victims v
        WHERE d.organization_id = $1::uuid AND d.id = v.id;
        """;

    // Forgets the person of a friend call that has ended. The row stays, so the limits and the account's pauses still count
    // it; the runtime role has no DELETE on this table. A pending call is left to the sweep that expires it.
    internal const string ForgetFriendRequestPeople = $"""
        WITH victims AS MATERIALIZED (
            SELECT r.id
            FROM omni_channel_friend_request r
            WHERE r.organization_id = $1::uuid
              AND r.provider_user_id IS NOT NULL
              AND r.created_at < $2::timestamptz
              AND r.status <> {ChannelFriendRequestStatusPending}
              AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = r.organization_id AND o.legal_hold)
            ORDER BY r.created_at
            LIMIT $3::integer
            FOR UPDATE OF r SKIP LOCKED
        )
        UPDATE omni_channel_friend_request u
        SET provider_user_id = NULL
        FROM victims v
        WHERE u.organization_id = $1::uuid AND u.id = v.id;
        """;

    // A change of a conversation marker that no connector took over. Deleting it leaves the marker as it is, and the next
    // read from the platform overwrites it. A newer intent starts the age again (ConversationMarkerSql.UpsertPush).
    internal const string PurgeMarkerPushes = """
        WITH victims AS MATERIALIZED (
            SELECT p.conversation_id, p.kind
            FROM omni_conversation_marker_push p
            WHERE p.organization_id = $1::uuid
              AND p.created_at < $2::timestamptz
              AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = p.organization_id AND o.legal_hold)
            LIMIT $3::integer
            FOR UPDATE OF p SKIP LOCKED
        )
        DELETE FROM omni_conversation_marker_push d
        USING victims v
        WHERE d.organization_id = $1::uuid AND d.conversation_id = v.conversation_id AND d.kind = v.kind;
        """;

    // Removes push registrations that ended; an active row has no invalidated_at and never matches. The locking select judges a row as
    // it is when it locks it, so one that its device registered again stays; SKIP LOCKED leaves a row that is being registered to a
    // later pass. No ORDER BY: every match goes, and LIMIT then stops the read at a full batch.
    internal const string PurgeInvalidatedPushDevices = """
        WITH victims AS MATERIALIZED (
            SELECT p.id
            FROM push_device p
            WHERE p.organization_id = $1::uuid
              AND p.invalidated_at < $2::timestamptz
              AND NOT EXISTS (SELECT 1 FROM organization o WHERE o.id = p.organization_id AND o.legal_hold)
            LIMIT $3::integer
            FOR UPDATE OF p SKIP LOCKED
        )
        DELETE FROM push_device d
        USING victims v
        WHERE d.organization_id = $1::uuid AND d.id = v.id;
        """;
}
