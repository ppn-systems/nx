// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.DataSubjects;

/// <summary>Export read statements of the data-subject request queue.</summary>
internal static partial class DataSubjectSql
{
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

    internal const string ListExportQuickReplies = $"""
        SELECT id, shortcut, title, body, attachment_object_ids, send_immediately, sort_order, created_at, updated_at
        FROM omni_quick_reply
        WHERE organization_id = $1 AND scope = {QuickReplyScopePersonal} AND owner_member_id = $2
        ORDER BY created_at, id;
        """;

    internal const string ListExportAnsweredWaits = """
        SELECT conversation_id, started_at, ended_at
        FROM omni_answered_wait
        WHERE organization_id = $1 AND member_id = $2
        ORDER BY ended_at, reply_message_id;
        """;

    internal const string ListExportReplyCounts = """
        SELECT bucket_at, channel_account_id, replies
        FROM omni_care_count
        WHERE organization_id = $1 AND member_id = $2
        ORDER BY bucket_at, channel_account_id;
        """;

    internal const string ListExportAnnouncements = """
        SELECT id, title, body, level, starts_at, ends_at, withdrawn_at, created_at
        FROM announcement
        WHERE organization_id = $1 AND author_member_id = $2
        ORDER BY created_at, id;
        """;

    internal const string ListExportAnnouncementReceipts = """
        SELECT announcement_id, created_at
        FROM announcement_receipt
        WHERE organization_id = $1 AND member_id = $2
        ORDER BY created_at, announcement_id;
        """;

    // An export is downloaded by the administrator who asked for it, so an anonymous poll gives neither the choice nor its time,
    // and the order is by ids, not by time.
    internal const string ListExportPollVotes = """
        SELECT p.room_id, v.message_id, p.anonymous,
               CASE WHEN p.anonymous THEN '{}'::text[]
                    ELSE ARRAY(SELECT o.option FROM unnest(p.options) WITH ORDINALITY AS o(option, position)
                               WHERE v.option_mask & (1 << (o.position::int - 1)) <> 0
                               ORDER BY o.position)
               END,
               CASE WHEN p.anonymous THEN NULL ELSE v.voted_at END
        FROM poll_vote v
        JOIN poll p ON p.organization_id = v.organization_id AND p.message_id = v.message_id
        WHERE v.organization_id = $1 AND v.member_id = $2
        ORDER BY p.room_id, v.message_id;
        """;

    internal const string ListExportPolls = """
        SELECT p.room_id, p.message_id, p.options
        FROM poll p
        JOIN message m ON m.organization_id = p.organization_id AND m.room_id = p.room_id AND m.id = p.message_id
        WHERE p.organization_id = $1 AND m.sender_id = $2
        ORDER BY m.created_at, p.message_id;
        """;

    internal const string ListExportSessions = """
        SELECT id, device_name, created_at, last_seen_at, revoked_at, revoke_reason
        FROM device_session
        WHERE organization_id = $1 AND member_id = $2
        ORDER BY created_at, id;
        """;
}
