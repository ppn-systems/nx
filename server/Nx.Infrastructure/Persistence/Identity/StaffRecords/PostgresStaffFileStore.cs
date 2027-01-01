// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.StaffRecords;
using Nx.Infrastructure.Persistence.Identity.Audit;
using Nx.Infrastructure.Persistence.Storage;

namespace Nx.Infrastructure.Persistence.Identity.StaffRecords;

/// <summary>
/// PostgreSQL <see cref="IStaffFileStore"/> under forced RLS. A <see cref="PostgresException"/> quotes row values, a file
/// name among them, so only its SQLSTATE leaves here.
/// </summary>
public sealed class PostgresStaffFileStore : IStaffFileStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresStaffFileStore"/>.</summary>
    public PostgresStaffFileStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<StaffFileRow>?> ListAsync(OrganizationId organizationId, Guid recordId, CancellationToken ct = default)
        => this.InSessionAsync<IReadOnlyList<StaffFileRow>?>(
            organizationId,
            async db =>
            {
                using (NpgsqlCommand count = Command(db, StaffFileSql.CountOfRecord, organizationId.Value, recordId))
                {
                    if (await count.ExecuteScalarAsync(ct).ConfigureAwait(false) is not int)
                    {
                        return null;
                    }
                }

                List<StaffFileRow> rows = [];
                using NpgsqlCommand select = Command(db, StaffFileSql.List, organizationId.Value, recordId);
                NpgsqlDataReader r = await select.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (r.ConfigureAwait(false))
                {
                    while (await r.ReadAsync(ct).ConfigureAwait(false))
                    {
                        rows.Add(new StaffFileRow(Read(r), r.GetString(10), r.GetInt64(11), r.GetString(12)));
                    }
                }

                return rows;
            },
            ct);

    /// <inheritdoc />
    public Task<int?> CountAsync(OrganizationId organizationId, Guid recordId, CancellationToken ct = default)
        => this.InSessionAsync(
            organizationId,
            async db =>
            {
                using NpgsqlCommand count = Command(db, StaffFileSql.CountOfRecord, organizationId.Value, recordId);
                return await count.ExecuteScalarAsync(ct).ConfigureAwait(false) as int?;
            },
            ct);

    /// <inheritdoc />
    public Task<StaffRecordFile?> FindByObjectAsync(OrganizationId organizationId, Guid objectId, CancellationToken ct = default)
        => this.InSessionAsync(
            organizationId,
            db => ReadOneAsync(db, StaffFileSql.SelectByObject, organizationId, objectId, ct),
            ct);

    /// <inheritdoc />
    public Task<StaffRecordFile?> FindAsync(OrganizationId organizationId, Guid fileId, CancellationToken ct = default)
        => this.InSessionAsync(
            organizationId,
            db => ReadOneAsync(db, StaffFileSql.SelectById, organizationId, fileId, ct),
            ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, Guid FileId)> AddAsync(
        OrganizationId organizationId,
        StaffRecordFile file,
        AuditLogEntry audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(audit);
        return this.InSessionAsync<(OpStatus, Guid)>(
            organizationId,
            async db =>
            {
                if (!await LockRecordAsync(db, organizationId, file.RecordId, ct).ConfigureAwait(false))
                {
                    return (OpStatus.NotFound, Guid.Empty);
                }

                // The same completion that ran beside this one and won.
                if (await ReadOneAsync(db, StaffFileSql.SelectByObject, organizationId, file.ObjectId, ct).ConfigureAwait(false) is { } done)
                {
                    return done.UploaderId == file.UploaderId && done.RecordId == file.RecordId
                        ? (OpStatus.Ok, done.Id)
                        : (OpStatus.NotFound, Guid.Empty);
                }

                using (NpgsqlCommand count = Command(db, StaffFileSql.CountOfRecord, organizationId.Value, file.RecordId))
                {
                    if (await count.ExecuteScalarAsync(ct).ConfigureAwait(false) is not int files || files >= StaffFileLimits.MaxFilesPerRecord)
                    {
                        return (OpStatus.Invalid, Guid.Empty);
                    }
                }

                if (!await LinkExistsAsync(db, organizationId, file.RecordId, file.ContractRowId, file.EventRowId, ct).ConfigureAwait(false))
                {
                    return (OpStatus.Invalid, Guid.Empty);
                }

                using (NpgsqlCommand commit = Command(db, StorageSql.CommitPendingObject, organizationId.Value, file.ObjectId))
                {
                    _ = commit.Parameters.AddWithValue(file.UploaderId);
                    _ = commit.Parameters.AddWithValue(file.CreatedAt);
                    if (await commit.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                    {
                        return (OpStatus.NotFound, Guid.Empty);
                    }
                }

                using (NpgsqlCommand insert = Command(db, StaffFileSql.Insert, organizationId.Value, file.Id))
                {
                    _ = insert.Parameters.AddWithValue(file.RecordId);
                    _ = insert.Parameters.AddWithValue(file.ObjectId);
                    _ = insert.Parameters.AddWithValue((short)file.Kind);
                    _ = insert.Parameters.AddWithValue(file.Name);
                    _ = insert.Parameters.Add(Uuid(file.ContractRowId));
                    _ = insert.Parameters.Add(Uuid(file.EventRowId));
                    _ = insert.Parameters.AddWithValue(file.UploaderId);
                    _ = insert.Parameters.AddWithValue(file.CreatedAt);
                    _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await EndMistakeAsync(db, organizationId, file.RecordId, file.Kind, ct).ConfigureAwait(false);
                await AuditLogWriter.InsertAuditLogAsync(db, organizationId, audit, ct).ConfigureAwait(false);
                await db.CommitAsync(ct).ConfigureAwait(false);
                return (OpStatus.Ok, file.Id);
            },
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> RecordAccessAsync(OrganizationId organizationId, Guid fileId, AuditLogEntry audit, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        return this.InSessionAsync(
            organizationId,
            async db =>
            {
                using (NpgsqlCommand there = Command(db, StaffFileSql.LockForAccess, organizationId.Value, fileId))
                {
                    if (await there.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                    {
                        return OpStatus.NotFound;
                    }
                }

                await AuditLogWriter.InsertAuditLogAsync(db, organizationId, audit, ct).ConfigureAwait(false);
                await db.CommitAsync(ct).ConfigureAwait(false);
                return OpStatus.Ok;
            },
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> ChangeAsync(
        OrganizationId organizationId,
        Guid fileId,
        long expectedVersion,
        StaffFileDetails details,
        Func<StaffRecordFile, AuditLogEntry> audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(audit);
        return this.InSessionAsync(
            organizationId,
            async db =>
            {
                StaffRecordFile? current = await LockAsync(db, organizationId, fileId, ct).ConfigureAwait(false);
                if (current is null)
                {
                    return OpStatus.NotFound;
                }

                if (current.Version != expectedVersion)
                {
                    return OpStatus.Stale;
                }

                if (current.Kind == details.Kind && current.Name == details.Name
                    && current.ContractRowId == details.ContractRowId && current.EventRowId == details.EventRowId)
                {
                    return OpStatus.Ok;
                }

                if (!await LinkExistsAsync(db, organizationId, current.RecordId, details.ContractRowId, details.EventRowId, ct).ConfigureAwait(false))
                {
                    return OpStatus.Invalid;
                }

                using (NpgsqlCommand update = Command(db, StaffFileSql.Update, organizationId.Value, fileId))
                {
                    _ = update.Parameters.AddWithValue((short)details.Kind);
                    _ = update.Parameters.AddWithValue(details.Name);
                    _ = update.Parameters.Add(Uuid(details.ContractRowId));
                    _ = update.Parameters.Add(Uuid(details.EventRowId));
                    _ = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await EndMistakeAsync(db, organizationId, current.RecordId, details.Kind, ct).ConfigureAwait(false);
                await AuditLogWriter.InsertAuditLogAsync(db, organizationId, audit(current), ct).ConfigureAwait(false);
                await db.CommitAsync(ct).ConfigureAwait(false);
                return OpStatus.Ok;
            },
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteAsync(
        OrganizationId organizationId,
        Guid fileId,
        Func<StaffRecordFile, AuditLogEntry> audit,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        return this.InSessionAsync(
            organizationId,
            async db =>
            {
                StaffRecordFile? current = await LockAsync(db, organizationId, fileId, ct).ConfigureAwait(false);
                if (current is null)
                {
                    return OpStatus.NotFound;
                }

                using (NpgsqlCommand hold = Command(db, StaffFileSql.SelectLegalHold, organizationId.Value, current.RecordId))
                {
                    if (await hold.ExecuteScalarAsync(ct).ConfigureAwait(false) is true)
                    {
                        return OpStatus.Conflict;
                    }
                }

                using (NpgsqlCommand delete = Command(db, StaffFileSql.Delete, organizationId.Value, fileId))
                {
                    _ = await delete.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await QueueObjectsAsync(db, organizationId, [current.ObjectId], nowUtc, ct).ConfigureAwait(false);
                await AuditLogWriter.InsertAuditLogAsync(db, organizationId, audit(current), ct).ConfigureAwait(false);
                await db.CommitAsync(ct).ConfigureAwait(false);
                return OpStatus.Ok;
            },
            ct);
    }

    /// <summary>
    /// Deletes the file rows that <paramref name="sql"/> names for <paramref name="recordId"/> and queues their objects, in
    /// the caller's transaction, which holds the record's lock.
    /// </summary>
    internal static async Task<List<(Guid FileId, StaffFileKind Kind)>> RemoveOfRecordAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        Guid recordId,
        string sql,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        List<(Guid FileId, StaffFileKind Kind)> removed = [];
        List<Guid> objects = [];
        using (NpgsqlCommand delete = Command(db, sql, organizationId.Value, recordId))
        {
            NpgsqlDataReader r = await delete.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (r.ConfigureAwait(false))
            {
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    removed.Add((r.GetGuid(0), (StaffFileKind)r.GetInt16(2)));
                    objects.Add(r.GetGuid(1));
                }
            }
        }

        if (objects.Count > 0)
        {
            await QueueObjectsAsync(db, organizationId, [.. objects], nowUtc, ct).ConfigureAwait(false);
        }

        return removed;
    }

    private static async Task QueueObjectsAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        Guid[] objectIds,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        using NpgsqlCommand queue = Command(db, StaffFileSql.QueueObjects, organizationId.Value);
        _ = queue.Parameters.AddWithValue(objectIds);
        _ = queue.Parameters.AddWithValue(nowUtc);
        _ = await queue.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    // The record first, then the file. The record of a file never changes, so the first read needs no lock.
    private static async Task<StaffRecordFile?> LockAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        Guid fileId,
        CancellationToken ct)
    {
        Guid recordId;
        using (NpgsqlCommand of = Command(db, StaffFileSql.SelectRecordOfFile, organizationId.Value, fileId))
        {
            if (await of.ExecuteScalarAsync(ct).ConfigureAwait(false) is not Guid found)
            {
                return null;
            }

            recordId = found;
        }

        return await LockRecordAsync(db, organizationId, recordId, ct).ConfigureAwait(false)
            ? await ReadOneAsync(db, StaffFileSql.LockFile, organizationId, fileId, ct).ConfigureAwait(false)
            : null;
    }

    private static async Task<bool> LockRecordAsync(OrganizationDbSession db, OrganizationId organizationId, Guid recordId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = Command(db, StaffFileSql.LockRecord, organizationId.Value, recordId);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
    }

    private static async Task<bool> LinkExistsAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        Guid recordId,
        Guid? contractRowId,
        Guid? eventRowId,
        CancellationToken ct)
    {
        Guid? row = contractRowId ?? eventRowId;
        if (row is null)
        {
            return true;
        }

        string sql = contractRowId is null ? StaffFileSql.EventRowExists : StaffFileSql.ContractRowExists;
        using NpgsqlCommand cmd = Command(db, sql, organizationId.Value, recordId);
        _ = cmd.Parameters.AddWithValue(row.Value);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
    }

    private static async Task EndMistakeAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        Guid recordId,
        StaffFileKind kind,
        CancellationToken ct)
    {
        if (StaffFilePolicy.EndsRemovalAsMistake(kind))
        {
            using NpgsqlCommand cmd = Command(db, StaffFileSql.EndRemovableAsMistake, organizationId.Value, recordId);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task<StaffRecordFile?> ReadOneAsync(
        OrganizationDbSession db,
        string sql,
        OrganizationId organizationId,
        Guid id,
        CancellationToken ct)
    {
        using NpgsqlCommand select = Command(db, sql, organizationId.Value, id);
        NpgsqlDataReader r = await select.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (r.ConfigureAwait(false))
        {
            return await r.ReadAsync(ct).ConfigureAwait(false) ? Read(r) : null;
        }
    }

    private static StaffRecordFile Read(NpgsqlDataReader r)
        => new()
        {
            Id = r.GetGuid(0),
            RecordId = r.GetGuid(1),
            ObjectId = r.GetGuid(2),
            Kind = (StaffFileKind)r.GetInt16(3),
            Name = r.GetString(4),
            ContractRowId = r.IsDBNull(5) ? null : r.GetGuid(5),
            EventRowId = r.IsDBNull(6) ? null : r.GetGuid(6),
            UploaderId = r.GetGuid(7),
            CreatedAt = r.GetFieldValue<DateTimeOffset>(8),
            Version = r.GetInt64(9),
        };

    private static NpgsqlCommand Command(OrganizationDbSession db, string sql, Guid organizationId, Guid? id = null)
    {
        NpgsqlCommand cmd = new(sql, db.Connection, db.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId);
        if (id is { } value)
        {
            _ = cmd.Parameters.AddWithValue(value);
        }

        return cmd;
    }

    private static NpgsqlParameter Uuid(Guid? value)
        => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value is { } v ? v : DBNull.Value };

    private async Task<T> InSessionAsync<T>(OrganizationId organizationId, Func<OrganizationDbSession, Task<T>> work, CancellationToken ct)
    {
        try
        {
            OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                return await work(db).ConfigureAwait(false);
            }
        }
        catch (PostgresException ex)
        {
            throw new InvalidOperationException($"A staff file statement failed with SQLSTATE {ex.SqlState}.");
        }
    }
}
