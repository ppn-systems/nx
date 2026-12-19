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
using Nx.Domain.Storage;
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

    // ---- Export reads ----

    /// <inheritdoc />
    public async Task<DataSubjectExportProfile?> GetExportProfileAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(DataSubjectSql.GetExportProfile, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);
            NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (r.ConfigureAwait(false))
            {
                if (!await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return MapProfile(r);
            }
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportMembership>> ListExportMembershipsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => this.QueryAsync(
            organizationId,
            DataSubjectSql.ListExportMemberships,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportMembership(r.GetGuid(0), r.GetInt16(1), r.GetInt16(2), r.GetFieldValue<DateTimeOffset>(3), r.GetInt64(4), r.GetInt64(5)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportMessage>> ListExportMessagesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DateTimeOffset afterCreatedAt,
        Guid afterMessageId,
        int limit,
        CancellationToken ct = default)
        => this.QueryAsync(
            organizationId,
            DataSubjectSql.ListExportMessages,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
                _ = cmd.Parameters.AddWithValue(afterCreatedAt);
                _ = cmd.Parameters.AddWithValue(afterMessageId);
                _ = cmd.Parameters.AddWithValue(limit);
            },
            static r => new DataSubjectExportMessage(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetInt64(2),
                r.GetFieldValue<DateTimeOffset>(3),
                r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4),
                r.IsDBNull(5) ? null : r.GetFieldValue<DateTimeOffset>(5),
                r.GetInt16(6),
                r.IsDBNull(7) ? null : r.GetGuid(7),
                r.IsDBNull(8) ? null : r.GetString(8),
                r.IsDBNull(9) ? null : r.GetGuid(9)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportAttachment>> ListExportAttachmentsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => this.QueryAsync(
            organizationId,
            DataSubjectSql.ListExportAttachments,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportAttachment(
                r.GetGuid(0),
                r.GetInt16(1),
                r.GetString(2),
                r.GetString(3),
                r.GetInt64(4),
                r.GetFieldValue<DateTimeOffset>(5),
                r.IsDBNull(6) ? null : r.GetFieldValue<DateTimeOffset>(6)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportAuditEvent>> ListExportAuditEventsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => this.QueryAsync(
            organizationId,
            DataSubjectSql.ListExportAuditEvents,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportAuditEvent(
                r.GetGuid(0),
                r.GetInt16(1),
                r.GetFieldValue<DateTimeOffset>(2),
                r.GetInt16(3),
                r.IsDBNull(4) ? null : r.GetGuid(4),
                r.IsDBNull(5) ? null : r.GetGuid(5),
                r.IsDBNull(6) ? null : r.GetGuid(6),
                r.IsDBNull(7) ? null : r.GetString(7)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportAck>> ListExportAcknowledgementsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => this.QueryAsync(
            organizationId,
            DataSubjectSql.ListExportAcknowledgements,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportAck(r.GetInt32(0), r.GetFieldValue<DateTimeOffset>(1)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportSession>> ListExportSessionsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => this.QueryAsync(
            organizationId,
            DataSubjectSql.ListExportSessions,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportSession(
                r.GetGuid(0),
                r.GetString(1),
                r.GetFieldValue<DateTimeOffset>(2),
                r.GetFieldValue<DateTimeOffset>(3),
                r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4),
                r.IsDBNull(5) ? null : r.GetInt16(5)),
            ct);

    // ---- Export object and expiry ----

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
        => this.QueryAsync(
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

    // ---- Member erasure ----

    /// <inheritdoc />
    public async Task<IReadOnlyList<DeviceSessionId>> ScrubMemberAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, byte revokeReason, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<DeviceSessionId> revoked = [];
            using (NpgsqlCommand ids = new(DataSubjectSql.LockActiveSessionIds, db.Connection, db.Transaction))
            {
                _ = ids.Parameters.AddWithValue(organizationId.Value);
                _ = ids.Parameters.AddWithValue(memberId.Value);
                NpgsqlDataReader r = await ids.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (r.ConfigureAwait(false))
                {
                    while (await r.ReadAsync(ct).ConfigureAwait(false))
                    {
                        revoked.Add(new DeviceSessionId(r.GetGuid(0)));
                    }
                }
            }

            _ = await ExecAsync(db, DataSubjectSql.QueueMemberExportObjects, ct, organizationId.Value, memberId.Value, nowUtc).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.CancelMemberExports, ct, organizationId.Value, memberId.Value).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.ScrubMember, ct, organizationId.Value, memberId.Value, nowUtc).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.DeleteMemberRoles, ct, organizationId.Value, memberId.Value).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.RevokeMemberSessions, ct, organizationId.Value, memberId.Value, nowUtc, (short)revokeReason).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.DeleteMemberSessionTokenLookups, ct, organizationId.Value, memberId.Value).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.DeleteMemberPushDevices, ct, organizationId.Value, memberId.Value).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return revoked;
        }
    }

    /// <inheritdoc />
    public async Task<int> DeleteMemberRelationsBatchAsync(OrganizationId organizationId, MemberId memberId, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            string[] statements =
            [
                DataSubjectSql.DeleteMemberFriendships,
                DataSubjectSql.DeleteMemberFriendRequests,
                DataSubjectSql.DeleteMemberRoomInvitations,
                DataSubjectSql.DeleteMemberConversationLabels,
                DataSubjectSql.DeleteMemberNotificationOutbox,
            ];

            int total = 0;
            for (int i = 0; i < statements.Length && total < limit; i++)
            {
                total += await ExecAsync(db, statements[i], ct, organizationId.Value, memberId.Value, limit - total).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return total;
        }
    }

    /// <inheritdoc />
    public async Task<int> RemoveMemberMembershipsBatchAsync(OrganizationId organizationId, MemberId memberId, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            // 1) Organization units first: lock the unit rows (ordered), drop the assignments, remember the managed rooms.
            List<Guid> managedRoomIds = [];
            int units = 0;
            using (NpgsqlCommand cmd = new(DataSubjectSql.LockMemberOrganizationUnits, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
                NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (r.ConfigureAwait(false))
                {
                    while (await r.ReadAsync(ct).ConfigureAwait(false))
                    {
                        units++;
                        managedRoomIds.Add(r.GetGuid(1));
                    }
                }
            }

            if (units > 0)
            {
                _ = await ExecAsync(db, DataSubjectSql.DeleteMemberOrganizationUnitAssignments, ct, organizationId.Value, memberId.Value).ConfigureAwait(false);
            }

            // 2) Then rooms: the managed rooms of those units plus one batch of the member's remaining rooms, locked in id order.
            HashSet<Guid> roomIds = [.. managedRoomIds];
            using (NpgsqlCommand cmd = new(DataSubjectSql.ListMemberRoomIdsBatch, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
                _ = cmd.Parameters.AddWithValue(limit);
                NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (r.ConfigureAwait(false))
                {
                    while (await r.ReadAsync(ct).ConfigureAwait(false))
                    {
                        _ = roomIds.Add(r.GetGuid(0));
                    }
                }
            }

            int removed = units;
            if (roomIds.Count > 0)
            {
                Guid[] ids = [.. roomIds];
                _ = await ExecAsync(db, DataSubjectSql.LockRooms, ct, organizationId.Value, ids).ConfigureAwait(false);
                removed += await ExecAsync(db, DataSubjectSql.DeleteMemberRoomMemberships, ct, organizationId.Value, memberId.Value, ids).ConfigureAwait(false);
                _ = await ExecAsync(db, DataSubjectSql.RecountRoomMemberCounts, ct, organizationId.Value, ids).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return removed;
        }
    }

    /// <inheritdoc />
    public async Task<int> QueueMemberProfileObjectsAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int queued = await ExecAsync(db, DataSubjectSql.QueueMemberProfileObjects, ct, organizationId.Value, memberId.Value, nowUtc).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return queued;
        }
    }

    // ---- Contact erasure ----

    /// <inheritdoc />
    public async Task ScrubContactAsync(OrganizationId organizationId, Guid contactId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<Guid> avatars = [];
            using (NpgsqlCommand cmd = new(DataSubjectSql.ListContactAvatarObjects, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(contactId);
                NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (r.ConfigureAwait(false))
                {
                    while (await r.ReadAsync(ct).ConfigureAwait(false))
                    {
                        avatars.Add(r.GetGuid(0));
                    }
                }
            }

            // Provider ids are read before they are replaced so the matching inbound-event payloads can still be found.
            List<string> providerIds = [];
            using (NpgsqlCommand cmd = new(DataSubjectSql.ListContactProviderIds, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(contactId);
                NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (r.ConfigureAwait(false))
                {
                    while (await r.ReadAsync(ct).ConfigureAwait(false))
                    {
                        providerIds.Add(r.GetString(0));
                    }
                }
            }

            if (providerIds.Count > 0)
            {
                _ = await ExecAsync(db, DataSubjectSql.RedactContactInboundEvents, ct, organizationId.Value, providerIds.ToArray()).ConfigureAwait(false);
            }

            _ = await ExecAsync(db, DataSubjectSql.ScrubContactConversationThreads, ct, organizationId.Value, contactId).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.ScrubContact, ct, organizationId.Value, contactId, nowUtc).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.ScrubContactIdentities, ct, organizationId.Value, contactId).ConfigureAwait(false);
            if (avatars.Count > 0)
            {
                _ = await ExecAsync(db, DataSubjectSql.QueueUnreferencedOmniMedia, ct, organizationId.Value, avatars.ToArray(), nowUtc).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<int> BlankInboundMessagesBatchAsync(OrganizationId organizationId, Guid contactId, DateTimeOffset nowUtc, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int blanked = 0;
            List<Guid> media = [];
            using (NpgsqlCommand cmd = new(DataSubjectSql.BlankInboundMessages, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(contactId);
                _ = cmd.Parameters.AddWithValue(limit);
                NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (r.ConfigureAwait(false))
                {
                    while (await r.ReadAsync(ct).ConfigureAwait(false))
                    {
                        blanked++;
                        if (!await r.IsDBNullAsync(0, ct).ConfigureAwait(false))
                        {
                            media.Add(r.GetGuid(0));
                        }
                    }
                }
            }

            if (media.Count > 0)
            {
                _ = await ExecAsync(db, DataSubjectSql.QueueUnreferencedOmniMedia, ct, organizationId.Value, media.ToArray(), nowUtc).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return blanked;
        }
    }

    private static async Task<int> ExecAsync(OrganizationDbSession db, string sql, CancellationToken ct, params object[] parameters)
    {
        using NpgsqlCommand cmd = new(sql, db.Connection, db.Transaction);
        for (int i = 0; i < parameters.Length; i++)
        {
            _ = cmd.Parameters.AddWithValue(parameters[i]);
        }

        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<T>> QueryAsync<T>(
        OrganizationId organizationId,
        string sql,
        Action<NpgsqlCommand> bind,
        Func<NpgsqlDataReader, T> map,
        CancellationToken ct)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, db.Connection, db.Transaction);
            bind(cmd);
            List<T> items = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    items.Add(map(reader));
                }
            }

            return items;
        }
    }

    private static DataSubjectExportProfile MapProfile(NpgsqlDataReader r)
        => new(
            r.GetGuid(0),
            r.GetString(1),
            r.IsDBNull(2) ? null : r.GetString(2),
            r.GetString(3),
            r.GetString(4),
            r.GetInt16(5),
            r.GetInt16(6),
            r.GetInt16(7),
            r.GetInt16(8),
            r.GetInt16(9),
            r.GetFieldValue<string[]>(10),
            r.GetFieldValue<DateTimeOffset>(11),
            r.IsDBNull(12) ? null : r.GetFieldValue<DateTimeOffset>(12),
            r.IsDBNull(13) ? null : r.GetGuid(13),
            r.IsDBNull(14) ? null : r.GetGuid(14),
            r.IsDBNull(15) ? null : r.GetFieldValue<DateTimeOffset>(15));

    private static bool IsTerminal(DataSubjectRequestStatus status)
        => status is not (DataSubjectRequestStatus.Queued or DataSubjectRequestStatus.Running);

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
