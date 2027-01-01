// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Storage;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.DataSubjects;

/// <summary>PostgreSQL <see cref="IDataSubjectRequestStore"/> over the force-RLS <c>data_subject_request</c> table (no DELETE grant: the queue is the compliance record).</summary>
public sealed class PostgresDataSubjectRequestStore : IDataSubjectRequestStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresDataSubjectRequestStore"/>.</summary>
    public PostgresDataSubjectRequestStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<(Guid RequestId, bool Created)> InsertAsync(DataSubjectRequest request, AuditLogEntry? audit, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, request.OrganizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using (NpgsqlCommand cmd = new(DataSubjectSql.InsertRequest, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(request.OrganizationId.Value);
                _ = cmd.Parameters.AddWithValue(request.Id);
                _ = cmd.Parameters.AddWithValue((short)request.Kind);
                _ = cmd.Parameters.Add(UuidParameter(request.SubjectMemberId?.Value));
                _ = cmd.Parameters.Add(UuidParameter(request.SubjectContactId));
                _ = cmd.Parameters.AddWithValue((short)request.Status);
                _ = cmd.Parameters.AddWithValue(request.RequestedBy.Value);
                _ = cmd.Parameters.AddWithValue(request.RequestedAt);
                _ = cmd.Parameters.AddWithValue(request.DueAt);
                _ = cmd.Parameters.AddWithValue(request.NextAttemptAt);
                _ = cmd.Parameters.Add(UuidParameter(request.SubjectChannelAccountId));
                _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)request.SubjectProviderUserId ?? DBNull.Value });
                object? inserted = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                if (inserted is Guid id)
                {
                    if (audit is not null)
                    {
                        await AuditLogWriter.InsertAuditLogAsync(db, request.OrganizationId, audit, ct).ConfigureAwait(false);
                    }

                    await db.CommitAsync(ct).ConfigureAwait(false);
                    return (id, true);
                }
            }

            using NpgsqlCommand existing = new(DataSubjectSql.GetActiveRequestId, db.Connection, db.Transaction);
            _ = existing.Parameters.AddWithValue(request.OrganizationId.Value);
            _ = existing.Parameters.AddWithValue((short)request.Kind);
            _ = existing.Parameters.AddWithValue(request.SubjectMemberId?.Value ?? request.SubjectContactId ?? request.SubjectChannelAccountId ?? Guid.Empty);
            _ = existing.Parameters.AddWithValue(request.SubjectProviderUserId ?? string.Empty);
            object? existingId = await existing.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return existingId is Guid found ? (found, false) : (Guid.Empty, false);
        }
    }

    /// <inheritdoc />
    public async Task<DataSubjectRequest?> GetAsync(OrganizationId organizationId, Guid requestId, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(DataSubjectSql.GetRequest, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(requestId);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false) ? Map(reader) : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DataSubjectRequest>> ListAsync(OrganizationId organizationId, int limit, Guid beforeRequestId, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(DataSubjectSql.ListRequests, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.Add(UuidParameter(beforeRequestId == Guid.Empty ? null : beforeRequestId));
            _ = cmd.Parameters.AddWithValue(limit);
            List<DataSubjectRequest> items = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    items.Add(Map(reader));
                }
            }

            return items;
        }
    }

    /// <inheritdoc />
    public async Task<DataSubjectRequest?> ClaimNextAsync(OrganizationId organizationId, DateTimeOffset nowUtc, DateTimeOffset leaseUntil, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(DataSubjectSql.ClaimNextRequest, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(nowUtc);
            _ = cmd.Parameters.AddWithValue(leaseUntil);
            DataSubjectRequest? claimed;
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                claimed = await reader.ReadAsync(ct).ConfigureAwait(false) ? Map(reader) : null;
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return claimed;
        }
    }

    /// <inheritdoc />
    public async Task<bool> SaveAsync(DataSubjectRequest request, AuditLogEntry? audit, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, request.OrganizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            bool? changed = await SaveCoreAsync(db, request, audit, ct).ConfigureAwait(false);
            if (changed is null)
            {
                return false;
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return changed.Value;
        }
    }

    /// <inheritdoc />
    public async Task<bool> CompleteExportAsync(DataSubjectRequest completed, AuditLogEntry audit, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(completed);
        ArgumentNullException.ThrowIfNull(audit);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, completed.OrganizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            if (completed.ResultObjectId is { } objectId)
            {
                using NpgsqlCommand commit = new(DataSubjectSql.CommitExportObject, db.Connection, db.Transaction);
                _ = commit.Parameters.AddWithValue(completed.OrganizationId.Value);
                _ = commit.Parameters.AddWithValue(objectId.Value);
                _ = commit.Parameters.AddWithValue(nowUtc);
                _ = await commit.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            bool? changed = await SaveCoreAsync(db, completed, audit, ct).ConfigureAwait(false);
            if (changed is null)
            {
                return false;
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return changed.Value;
        }
    }

    /// <inheritdoc />
    public async Task ClearReplayIdentifiersAsync(OrganizationId organizationId, DateTimeOffset completedUpToUtc, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(DataSubjectSql.ClearReplayIdentifiers, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(completedUpToUtc);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task<bool?> SaveCoreAsync(OrganizationDbSession db, DataSubjectRequest request, AuditLogEntry? audit, CancellationToken ct)
    {
        DataSubjectRequestStatus? previous = null;
        short previousPhase = 0;
        using (NpgsqlCommand lockCmd = new(DataSubjectSql.LockRequestStatus, db.Connection, db.Transaction))
        {
            _ = lockCmd.Parameters.AddWithValue(request.OrganizationId.Value);
            _ = lockCmd.Parameters.AddWithValue(request.Id);
            NpgsqlDataReader locked = await lockCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (locked.ConfigureAwait(false))
            {
                if (await locked.ReadAsync(ct).ConfigureAwait(false))
                {
                    previous = (DataSubjectRequestStatus)(byte)locked.GetInt16(0);
                    previousPhase = locked.GetInt16(1);
                }
            }
        }

        if (previous is null)
        {
            return null;
        }

        // Compare-and-set: a late worker holding a stale copy must never revive or rewrite a finished request. Only the
        // retention expiry (Completed to Expired) may leave a terminal state.
        if (IsTerminal(previous.Value) && !(previous.Value == DataSubjectRequestStatus.Completed && request.Status == DataSubjectRequestStatus.Expired))
        {
            return null;
        }

        // The phase only moves forward, so a failure or retry write-back from a stale copy cannot repeat finished phases.
        short phase = Math.Max(previousPhase, request.Phase);

        using (NpgsqlCommand cmd = new(DataSubjectSql.SaveRequest, db.Connection, db.Transaction))
        {
            _ = cmd.Parameters.AddWithValue(request.OrganizationId.Value);
            _ = cmd.Parameters.AddWithValue(request.Id);
            _ = cmd.Parameters.AddWithValue((short)request.Status);
            _ = cmd.Parameters.AddWithValue(phase);
            _ = cmd.Parameters.AddWithValue(request.Attempts);
            _ = cmd.Parameters.AddWithValue(request.NextAttemptAt);
            _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)request.LockedUntil ?? DBNull.Value });
            _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)request.CompletedAt ?? DBNull.Value });
            _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)request.ExpiresAt ?? DBNull.Value });
            _ = cmd.Parameters.Add(UuidParameter(request.ResultObjectId?.Value));
            _ = cmd.Parameters.AddWithValue(request.ResultSizeBytes);
            _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = request.FailureCode is { } code ? (short)code : DBNull.Value });
            _ = cmd.Parameters.AddWithValue(request.MessageCount);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        bool statusChanged = previous != request.Status;
        if (statusChanged && audit is not null)
        {
            await AuditLogWriter.InsertAuditLogAsync(db, request.OrganizationId, audit, ct).ConfigureAwait(false);
        }

        return statusChanged;
    }

    /// <inheritdoc />
    public async Task EnsureExportObjectAsync(StorageObjectRecord pending, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pending);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, pending.OrganizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(DataSubjectSql.EnsureExportObject, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(pending.OrganizationId.Value);
            _ = cmd.Parameters.AddWithValue(pending.Id.Value);
            _ = cmd.Parameters.AddWithValue(pending.UploaderId.Value);
            _ = cmd.Parameters.AddWithValue(pending.ObjectKey);
            _ = cmd.Parameters.AddWithValue(pending.OriginalFileName);
            _ = cmd.Parameters.AddWithValue(pending.ContentType);
            _ = cmd.Parameters.AddWithValue(pending.SizeBytes);
            _ = cmd.Parameters.AddWithValue(pending.CreatedAt);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectRequest>> ListExpiredExportsAsync(OrganizationId organizationId, DateTimeOffset nowUtc, int limit, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExpiredExports,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(nowUtc);
                _ = cmd.Parameters.AddWithValue(limit);
            },
            static r => Map(r),
            ct);

    /// <inheritdoc />
    public async Task<bool> QueueObjectDeletionAsync(OrganizationId organizationId, StorageObjectId objectId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(DataSubjectSql.QueueObjectDeletion, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(objectId.Value);
            _ = cmd.Parameters.AddWithValue(nowUtc);
            bool found = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
            await db.CommitAsync(ct).ConfigureAwait(false);
            return found;
        }
    }

    private static bool IsTerminal(DataSubjectRequestStatus status)
        => status is not (DataSubjectRequestStatus.Queued or DataSubjectRequestStatus.Running);

    private static NpgsqlParameter UuidParameter(Guid? value)
        => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value is { } v ? v : DBNull.Value };

    private static DataSubjectRequest Map(NpgsqlDataReader r)
        => new()
        {
            OrganizationId = new OrganizationId(r.GetGuid(0)),
            Id = r.GetGuid(1),
            Kind = (DataSubjectRequestKind)(byte)r.GetInt16(2),
            SubjectMemberId = r.IsDBNull(3) ? null : new MemberId(r.GetGuid(3)),
            SubjectContactId = r.IsDBNull(4) ? null : r.GetGuid(4),
            Status = (DataSubjectRequestStatus)(byte)r.GetInt16(5),
            Phase = r.GetInt16(6),
            RequestedBy = new MemberId(r.GetGuid(7)),
            RequestedAt = r.GetFieldValue<DateTimeOffset>(8),
            DueAt = r.GetFieldValue<DateTimeOffset>(9),
            Attempts = r.GetInt16(10),
            NextAttemptAt = r.GetFieldValue<DateTimeOffset>(11),
            LockedUntil = r.IsDBNull(12) ? null : r.GetFieldValue<DateTimeOffset>(12),
            CompletedAt = r.IsDBNull(14) ? null : r.GetFieldValue<DateTimeOffset>(14),
            ExpiresAt = r.IsDBNull(15) ? null : r.GetFieldValue<DateTimeOffset>(15),
            ResultObjectId = r.IsDBNull(16) ? null : new StorageObjectId(r.GetGuid(16)),
            ResultSizeBytes = r.GetInt64(17),
            FailureCode = r.IsDBNull(18) ? null : (byte)r.GetInt16(18),
            MessageCount = r.GetInt64(19),
            SubjectChannelAccountId = r.IsDBNull(20) ? null : r.GetGuid(20),
            SubjectProviderUserId = r.IsDBNull(21) ? null : r.GetString(21),
        };
}
