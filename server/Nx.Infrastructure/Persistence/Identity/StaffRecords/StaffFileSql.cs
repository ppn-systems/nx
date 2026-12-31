// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Identity.StaffRecords;

/// <summary>
/// Statements of the files of staff records. <c>$1</c> is the organization. Lock order: member, record, file, object.
/// </summary>
internal static class StaffFileSql
{
    // $2 record. Newest first; the uploader's name is empty after their erasure.
    internal const string List = $"""
        SELECT f.id, f.record_id, f.object_id, f.kind, f.name, f.contract_row_id, f.event_row_id, f.uploader_id, f.created_at, f.version,
               o.content_type, o.size_bytes,
               COALESCE((SELECT m.display_name FROM member m
                         WHERE m.organization_id = $1 AND m.id = f.uploader_id AND m.erased_at IS NULL), '')
        FROM staff_record_file f
        JOIN storage_object o ON o.organization_id = $1 AND o.id = f.object_id
        WHERE f.organization_id = $1 AND f.record_id = $2
        ORDER BY f.created_at DESC, f.id DESC;
        """;

    // $2 record: no row when there is no such record.
    internal const string CountOfRecord = """
        SELECT (SELECT count(*) FROM staff_record_file f WHERE f.organization_id = $1 AND f.record_id = r.id)::int
        FROM staff_record r
        WHERE r.organization_id = $1 AND r.id = $2;
        """;

    // $2 object.
    internal const string SelectByObject = """
        SELECT id, record_id, object_id, kind, name, contract_row_id, event_row_id, uploader_id, created_at, version
        FROM staff_record_file
        WHERE organization_id = $1 AND object_id = $2;
        """;

    // $2 file. Only a file whose object is still committed can be handed out.
    internal const string SelectById = $"""
        SELECT f.id, f.record_id, f.object_id, f.kind, f.name, f.contract_row_id, f.event_row_id, f.uploader_id, f.created_at, f.version
        FROM staff_record_file f
        JOIN storage_object o ON o.organization_id = $1 AND o.id = f.object_id AND o.status = {StorageObjectStatusCommitted}
        WHERE f.organization_id = $1 AND f.id = $2;
        """;

    // As SelectById, holding both rows until the audit row of the opening is committed.
    internal const string LockForAccess = $"""
        SELECT f.id
        FROM staff_record_file f
        JOIN storage_object o ON o.organization_id = $1 AND o.id = f.object_id AND o.status = {StorageObjectStatusCommitted}
        WHERE f.organization_id = $1 AND f.id = $2
        FOR SHARE;
        """;

    // $2 file.
    internal const string SelectRecordOfFile = """
        SELECT record_id FROM staff_record_file WHERE organization_id = $1 AND id = $2;
        """;

    // $2 file, after its record is locked.
    internal const string LockFile = """
        SELECT id, record_id, object_id, kind, name, contract_row_id, event_row_id, uploader_id, created_at, version
        FROM staff_record_file
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    // $2 record.
    internal const string LockRecord = """
        SELECT id FROM staff_record WHERE organization_id = $1 AND id = $2 FOR UPDATE;
        """;

    // $2 record.
    internal const string SelectLegalHold = """
        SELECT o.legal_hold
        FROM staff_record r
        JOIN organization o ON o.id = r.organization_id
        WHERE r.organization_id = $1 AND r.id = $2;
        """;

    // $2 record, $3 contract row.
    internal const string ContractRowExists = """
        SELECT 1 FROM staff_contract WHERE organization_id = $1 AND record_id = $2 AND id = $3;
        """;

    // $2 record, $3 event.
    internal const string EventRowExists = """
        SELECT 1 FROM staff_event WHERE organization_id = $1 AND record_id = $2 AND id = $3;
        """;

    internal const string Insert = """
        INSERT INTO staff_record_file
            (organization_id, id, record_id, object_id, kind, name, contract_row_id, event_row_id, uploader_id, created_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10);
        """;

    // $2 file, $3 kind, $4 name, $5 contract row, $6 event.
    internal const string Update = """
        UPDATE staff_record_file
        SET kind = $3, name = $4, contract_row_id = $5, event_row_id = $6, version = version + 1
        WHERE organization_id = $1 AND id = $2;
        """;

    // $2 record. The record's version stays: a file must not spoil a form that is open beside it.
    internal const string EndRemovableAsMistake = """
        UPDATE staff_record SET removable_as_mistake = false
        WHERE organization_id = $1 AND id = $2 AND removable_as_mistake;
        """;

    internal const string Delete = """
        DELETE FROM staff_record_file WHERE organization_id = $1 AND id = $2;
        """;

    // $2 record. Every file of the record goes; returns what went.
    internal const string DeleteOfRecord = """
        DELETE FROM staff_record_file WHERE organization_id = $1 AND record_id = $2
        RETURNING id, object_id, kind;
        """;

    // $2 record. The CVs of an erased member whose leaving date is set.
    internal const string DeleteCvsOfRecord = $"""
        DELETE FROM staff_record_file WHERE organization_id = $1 AND record_id = $2 AND kind = {StaffFileKindCv}
        RETURNING id, object_id, kind;
        """;

    // $2 objects, $3 now. In the transaction that deletes the file rows; the store is emptied by the purge.
    internal const string QueueObjects = $"""
        UPDATE storage_object
        SET status = {StorageObjectStatusPendingDelete},
            purge_requested_at = COALESCE(purge_requested_at, $3),
            purge_attempts = 0,
            purge_next_attempt_at = COALESCE(purge_next_attempt_at, $3)
        WHERE organization_id = $1 AND id = ANY($2::uuid[]) AND purpose = {StorageObjectPurposeStaffRecordFile};
        """;
}
