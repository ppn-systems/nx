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
        SELECT status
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
}
