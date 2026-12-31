// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Storage;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Infrastructure.Persistence.Storage;

/// <summary>
/// PostgreSQL implementation of <see cref="IStorageObjectStore"/> with per-organization isolation and RLS.
/// </summary>
public sealed class PostgresStorageObjectStore : IStorageObjectStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresStorageObjectStore"/>.</summary>
    public PostgresStorageObjectStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task CreatePendingObjectAsync(
        OrganizationId organizationId,
        StorageObjectRecord record,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(StorageSql.InsertPendingObject);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(record.Id.Value);
            _ = first.Parameters.AddWithValue(record.UploaderId.Value);
            _ = first.Parameters.AddWithValue(record.RoomId is { } r ? r.Value : DBNull.Value);
            _ = first.Parameters.AddWithValue((short)record.Purpose);
            _ = first.Parameters.AddWithValue(record.ObjectKey);
            _ = first.Parameters.AddWithValue(record.OriginalFileName);
            _ = first.Parameters.AddWithValue(record.ContentType);
            _ = first.Parameters.AddWithValue(record.SizeBytes);
            _ = first.Parameters.AddWithValue(record.ImageWidth);
            _ = first.Parameters.AddWithValue(record.ImageHeight);
            _ = first.Parameters.AddWithValue((short)record.Status);
            _ = first.Parameters.AddWithValue(record.CreatedAt);
            _ = await db.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<StorageObjectRecord?> GetObjectAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(StorageSql.GetObjectById);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(objectId.Value);

            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return await ReadStorageObjectAsync(reader, ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task<StorageObjectRecord> ReadStorageObjectAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        Guid? uploaderGuid = await reader.ReadNullableGuidAsync(2, ct).ConfigureAwait(false);
        Guid? roomGuid = await reader.ReadNullableGuidAsync(3, ct).ConfigureAwait(false);
        DateTimeOffset createdAt = await reader.GetFieldValueAsync<DateTimeOffset>(12, ct).ConfigureAwait(false);
        DateTimeOffset? committedAt = await reader.ReadNullableDateTimeOffsetAsync(13, ct).ConfigureAwait(false);

        return new StorageObjectRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = new StorageObjectId(reader.GetGuid(1)),
            UploaderId = uploaderGuid is { } u ? new MemberId(u) : default,
            RoomId = roomGuid is { } r ? new RoomId(r) : null,
            Purpose = (StorageObjectPurpose)reader.GetInt16(4),
            ObjectKey = reader.GetString(5),
            OriginalFileName = reader.GetString(6),
            ContentType = reader.GetString(7),
            SizeBytes = reader.GetInt64(8),
            ImageWidth = reader.GetInt32(9),
            ImageHeight = reader.GetInt32(10),
            Status = (StorageObjectStatus)reader.GetInt16(11),
            CreatedAt = createdAt,
            CommittedAt = committedAt,
        };
    }

    /// <inheritdoc />
    public async Task<bool> CommitObjectAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        MemberId uploaderId,
        DateTimeOffset committedAtUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(StorageSql.CommitPendingObject);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(objectId.Value);
            _ = first.Parameters.AddWithValue(uploaderId.Value);
            _ = first.Parameters.AddWithValue(committedAtUtc);

            object? scalar = await db.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return scalar is not null;
        }
    }

    /// <inheritdoc />
    public async Task<bool> CloneCommittedObjectAsync(
        OrganizationId organizationId,
        StorageObjectId sourceObjectId,
        StorageObjectId cloneObjectId,
        RoomId destinationRoomId,
        MemberId uploaderId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(StorageSql.CloneCommittedObject);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(sourceObjectId.Value);
            _ = first.Parameters.AddWithValue(cloneObjectId.Value);
            _ = first.Parameters.AddWithValue(destinationRoomId.Value);
            _ = first.Parameters.AddWithValue(uploaderId.Value);
            _ = first.Parameters.AddWithValue(nowUtc.ToUniversalTime());

            object? scalar = await db.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return scalar is not null;
        }
    }

    /// <inheritdoc />
    public async Task<AttachmentSendFacts?> GetAttachmentSendFactsAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        MemberId senderId,
        Guid clientMessageId,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenReadAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(StorageSql.GetAttachmentSendFacts);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(objectId.Value);
            _ = first.Parameters.AddWithValue(senderId.Value);
            _ = first.Parameters.AddWithValue(clientMessageId);

            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                StorageObjectRecord record = await ReadStorageObjectAsync(reader, ct).ConfigureAwait(false);
                return new AttachmentSendFacts(record, reader.GetBoolean(14), reader.GetBoolean(15));
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrganizationId>> ListOrganizationIdsAsync(CancellationToken ct = default)
    {
        NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(StorageSql.ListOrganizationIds, connection);
            List<OrganizationId> ids = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    ids.Add(new OrganizationId(reader.GetGuid(0)));
                }
            }

            return ids;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PendingObjectRef>> ListExpiredPendingObjectsAsync(
        OrganizationId organizationId,
        DateTimeOffset createdBeforeUtc,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(StorageSql.ListExpiredPendingObjects);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(createdBeforeUtc);
            _ = first.Parameters.AddWithValue(limit);

            List<PendingObjectRef> items = [];
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    items.Add(new PendingObjectRef(new StorageObjectId(reader.GetGuid(0)), reader.GetString(1)));
                }
            }

            return items;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<StorageObjectId>> DeleteExpiredPendingObjectsAsync(
        OrganizationId organizationId,
        IReadOnlyList<StorageObjectId> objectIds,
        DateTimeOffset createdBeforeUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(objectIds);
        if (objectIds.Count == 0)
        {
            return [];
        }

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(StorageSql.DeleteExpiredPendingObjects);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(ToGuids(objectIds));
            _ = first.Parameters.AddWithValue(createdBeforeUtc.ToUniversalTime());

            List<StorageObjectId> removed = [];
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    removed.Add(new StorageObjectId(reader.GetGuid(0)));
                }
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return removed;
        }
    }

    /// <inheritdoc />
    public async Task QueueAbandonedStaffUploadsAsync(
        OrganizationId organizationId,
        DateTimeOffset createdBeforeUtc,
        DateTimeOffset nowUtc,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(StorageSql.QueueAbandonedStaffUploads);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(createdBeforeUtc.ToUniversalTime());
            _ = first.Parameters.AddWithValue(nowUtc.ToUniversalTime());
            _ = first.Parameters.AddWithValue(limit);

            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PendingObjectRef>> ListAbandonedStaffDeletionsAsync(
        OrganizationId organizationId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(StorageSql.ListAbandonedStaffDeletions);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(limit);

            List<PendingObjectRef> items = [];
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    items.Add(new PendingObjectRef(new StorageObjectId(reader.GetGuid(0)), reader.GetString(1)));
                }
            }

            return items;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PendingObjectDeletion>> ListObjectsPendingDeletionAsync(
        OrganizationId organizationId,
        DateTimeOffset nowUtc,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(StorageSql.ListObjectsPendingDeletion);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(nowUtc.ToUniversalTime());
            _ = first.Parameters.AddWithValue(limit);

            List<PendingObjectDeletion> items = [];
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    items.Add(new PendingObjectDeletion(new StorageObjectId(reader.GetGuid(0)), reader.GetString(1), reader.GetInt32(2), reader.GetBoolean(3)));
                }
            }

            return items;
        }
    }

    /// <inheritdoc />
    public async Task<int> CompleteObjectDeletionsAsync(
        OrganizationId organizationId,
        IReadOnlyList<StorageObjectId> objectIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(objectIds);
        if (objectIds.Count == 0)
        {
            return 0;
        }

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(StorageSql.CompleteObjectDeletions);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(ToGuids(objectIds));

            int removed = 0;
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    removed++;
                }
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return removed;
        }
    }

    /// <inheritdoc />
    public async Task RecordObjectDeletionFailuresAsync(
        OrganizationId organizationId,
        IReadOnlyList<ObjectDeletionRetry> retries,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(retries);
        if (retries.Count == 0)
        {
            return;
        }

        Guid[] ids = new Guid[retries.Count];
        DateTimeOffset[] nextAttempts = new DateTimeOffset[retries.Count];
        for (int i = 0; i < retries.Count; i++)
        {
            ids[i] = retries[i].Id.Value;
            nextAttempts[i] = retries[i].NextAttemptUtc.ToUniversalTime();
        }

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(StorageSql.RecordObjectDeletionFailures);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(ids);
            _ = first.Parameters.AddWithValue(nextAttempts);

            _ = await db.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    private static Guid[] ToGuids(IReadOnlyList<StorageObjectId> objectIds)
    {
        Guid[] ids = new Guid[objectIds.Count];
        for (int i = 0; i < objectIds.Count; i++)
        {
            ids[i] = objectIds[i].Value;
        }

        return ids;
    }
}
