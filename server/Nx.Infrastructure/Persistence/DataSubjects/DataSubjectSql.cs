// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.DataSubjects;

/// <summary>Hand-written SQL for the data-subject request queue. Every statement carries <c>organization_id</c> (forced RLS also applies).</summary>
internal static partial class DataSubjectSql
{
    private const string Columns =
        "organization_id, id, kind, subject_member_id, subject_contact_id, status, phase, requested_by, requested_at, due_at, "
        + "attempts, next_attempt_at, locked_until, started_at, completed_at, expires_at, result_object_id, result_size_bytes, "
        + "failure_code, message_count, subject_channel_account_id, subject_provider_user_id";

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

    // $2 a contact id: the contact it was merged into, or itself.
    internal const string GetContactMergeRoot = """
        SELECT COALESCE(merged_into_id, id)
        FROM omni_contact
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string InsertRequest = $"""
        INSERT INTO data_subject_request (
            organization_id, id, kind, subject_member_id, subject_contact_id, status, phase, requested_by,
            requested_at, due_at, attempts, next_attempt_at, subject_channel_account_id, subject_provider_user_id)
        VALUES ($1, $2, $3, $4, $5, $6, 0, $7, $8, $9, 0, $10, $11, $12)
        ON CONFLICT (organization_id, kind, (COALESCE(subject_member_id, subject_contact_id, subject_channel_account_id)), (COALESCE(subject_provider_user_id, '')))
            WHERE status IN ({DataSubjectRequestStatusQueued}, {DataSubjectRequestStatusRunning})
        DO NOTHING
        RETURNING id;
        """;

    internal const string GetActiveRequestId = $"""
        SELECT id
        FROM data_subject_request
        WHERE organization_id = $1 AND kind = $2
          AND COALESCE(subject_member_id, subject_contact_id, subject_channel_account_id) = $3
          AND COALESCE(subject_provider_user_id, '') = $4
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

    // The raw group-sender provider id is kept only while the request can still run. A completed erasure keeps it for a short
    // window more, so that the erasure journal can repeat it after a restore (ClearReplayIdentifiers ends the window).
    internal const string SaveRequest = $"""
        UPDATE data_subject_request
        SET status = $3, phase = $4, attempts = $5, next_attempt_at = $6, locked_until = $7, completed_at = $8,
            expires_at = $9, result_object_id = $10, result_size_bytes = $11, failure_code = $12, message_count = $13,
            subject_provider_user_id = CASE
                WHEN $3::smallint IN ({DataSubjectRequestStatusFailed}, {DataSubjectRequestStatusExpired}, {DataSubjectRequestStatusBlocked})
                     OR ($3::smallint = {DataSubjectRequestStatusCompleted} AND kind <> {DataSubjectRequestKindGroupSenderErasure})
                THEN NULL ELSE subject_provider_user_id END
        WHERE organization_id = $1 AND id = $2;
        """;

    // $2 the completion time at or before which the window of a completed group-sender erasure has ended.
    internal const string ClearReplayIdentifiers = $"""
        UPDATE data_subject_request
        SET subject_provider_user_id = NULL
        WHERE organization_id = $1
          AND kind = {DataSubjectRequestKindGroupSenderErasure}
          AND status = {DataSubjectRequestStatusCompleted}
          AND completed_at <= $2
          AND subject_provider_user_id IS NOT NULL;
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
          AND kind IN ({DataSubjectRequestKindExport}, {DataSubjectRequestKindGroupSenderExport}, {DataSubjectRequestKindContactExport})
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
}
