// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Infrastructure.Persistence.Storage;

/// <summary>
/// PostgreSQL implementation of <see cref="IStorageObjectDeletionQueue"/> with per-organization isolation and RLS.
/// </summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "A queue of the database, not a collection type.")]
public sealed class PostgresStorageObjectDeletionQueue : IStorageObjectDeletionQueue
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresStorageObjectDeletionQueue"/>.</summary>
    public PostgresStorageObjectDeletionQueue(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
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
