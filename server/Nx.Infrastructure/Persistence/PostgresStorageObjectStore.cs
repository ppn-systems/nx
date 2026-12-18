// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Storage;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Infrastructure.Persistence;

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

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(StorageSql.InsertPendingObject, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(record.Id.Value);
            _ = cmd.Parameters.AddWithValue(record.UploaderId.Value);
            _ = cmd.Parameters.AddWithValue(record.RoomId is { } r ? r.Value : DBNull.Value);
            _ = cmd.Parameters.AddWithValue((short)record.Purpose);
            _ = cmd.Parameters.AddWithValue(record.ObjectKey);
            _ = cmd.Parameters.AddWithValue(record.OriginalFileName);
            _ = cmd.Parameters.AddWithValue(record.ContentType);
            _ = cmd.Parameters.AddWithValue(record.SizeBytes);
            _ = cmd.Parameters.AddWithValue(record.ImageWidth);
            _ = cmd.Parameters.AddWithValue(record.ImageHeight);
            _ = cmd.Parameters.AddWithValue((short)record.Status);
            _ = cmd.Parameters.AddWithValue(record.CreatedAt);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<StorageObjectRecord?> GetObjectAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(StorageSql.GetObjectById, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(objectId.Value);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(StorageSql.CommitPendingObject, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(objectId.Value);
            _ = cmd.Parameters.AddWithValue(uploaderId.Value);
            _ = cmd.Parameters.AddWithValue(committedAtUtc);

            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return scalar is not null;
        }
    }
}
