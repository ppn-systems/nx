// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Persistence.Identity;

namespace Nx.Infrastructure.Persistence.DataSubjects;

/// <summary>PostgreSQL <see cref="IDataSubjectStore"/> over the force-RLS <c>data_subject_request</c> table (no DELETE grant: the queue is the compliance record).</summary>
public sealed class PostgresDataSubjectStore : IDataSubjectStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresDataSubjectStore"/>.</summary>
    public PostgresDataSubjectStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<DataSubjectSubjectState> GetMemberStateAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            bool? erased = await ReadFlagAsync(db, DataSubjectSql.GetMemberErased, organizationId.Value, memberId.Value, ct).ConfigureAwait(false);
            if (erased is null)
            {
                return new DataSubjectSubjectState(false, false, false);
            }

            List<Guid> owners = await OwnerGuard.LockActiveOwnersAsync(db, organizationId, nowUtc, ct).ConfigureAwait(false);
            return new DataSubjectSubjectState(true, erased.Value, owners.Count == 1 && owners[0] == memberId.Value);
        }
    }

    /// <inheritdoc />
    public async Task<DataSubjectSubjectState> GetContactStateAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            bool? erased = await ReadFlagAsync(db, DataSubjectSql.GetContactErased, organizationId.Value, contactId, ct).ConfigureAwait(false);
            return erased is null ? new DataSubjectSubjectState(false, false, false) : new DataSubjectSubjectState(true, erased.Value, false);
        }
    }

    /// <inheritdoc />
    public async Task<bool> IsMemberErasedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await ReadFlagAsync(db, DataSubjectSql.GetMemberErased, organizationId.Value, memberId.Value, ct).ConfigureAwait(false) == true;
        }
    }

    /// <inheritdoc />
    public async Task<bool> IsOrganizationOnLegalHoldAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(DataSubjectSql.GetOrganizationLegalHold, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            object? value = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return value is true;
        }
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
            _ = existing.Parameters.AddWithValue(request.SubjectMemberId?.Value ?? request.SubjectContactId ?? Guid.Empty);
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
            DataSubjectRequestStatus? previous;
            using (NpgsqlCommand lockCmd = new(DataSubjectSql.LockRequestStatus, db.Connection, db.Transaction))
            {
                _ = lockCmd.Parameters.AddWithValue(request.OrganizationId.Value);
                _ = lockCmd.Parameters.AddWithValue(request.Id);
                object? status = await lockCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                previous = status is short s ? (DataSubjectRequestStatus)(byte)s : null;
            }

            if (previous is null)
            {
                return false;
            }

            using (NpgsqlCommand cmd = new(DataSubjectSql.SaveRequest, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(request.OrganizationId.Value);
                _ = cmd.Parameters.AddWithValue(request.Id);
                _ = cmd.Parameters.AddWithValue((short)request.Status);
                _ = cmd.Parameters.AddWithValue(request.Phase);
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

            await db.CommitAsync(ct).ConfigureAwait(false);
            return statusChanged;
        }
    }

    private static NpgsqlParameter UuidParameter(Guid? value)
        => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value is { } v ? v : DBNull.Value };

    private static async Task<bool?> ReadFlagAsync(OrganizationDbSession db, string sql, Guid organizationId, Guid id, CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(sql, db.Connection, db.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId);
        _ = cmd.Parameters.AddWithValue(id);
        object? value = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return value is bool flag ? flag : null;
    }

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
            StartedAt = r.IsDBNull(13) ? null : r.GetFieldValue<DateTimeOffset>(13),
            CompletedAt = r.IsDBNull(14) ? null : r.GetFieldValue<DateTimeOffset>(14),
            ExpiresAt = r.IsDBNull(15) ? null : r.GetFieldValue<DateTimeOffset>(15),
            ResultObjectId = r.IsDBNull(16) ? null : new StorageObjectId(r.GetGuid(16)),
            ResultSizeBytes = r.GetInt64(17),
            FailureCode = r.IsDBNull(18) ? null : (byte)r.GetInt16(18),
            MessageCount = r.GetInt64(19),
        };
}
