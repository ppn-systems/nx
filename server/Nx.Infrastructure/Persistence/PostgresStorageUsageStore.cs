// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Persistence.Identity;

namespace Nx.Infrastructure.Persistence;

/// <summary>PostgreSQL implementation of <see cref="IStorageUsageStore"/> with per-organization isolation and RLS.</summary>
public sealed class PostgresStorageUsageStore : IStorageUsageStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresStorageUsageStore"/>.</summary>
    public PostgresStorageUsageStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<long> GetUsedBytesAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand command = new(StorageUsageSql.GetUsedBytes, db.Connection, db.Transaction);
            _ = command.Parameters.AddWithValue(organizationId.Value);
            return (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        }
    }

    /// <inheritdoc />
    public async Task<StorageUsageFigures> GetUsageAsync(
        OrganizationId organizationId,
        MemberId callerId,
        DateTimeOffset firstMonthUtc,
        CancellationToken ct = default)
    {
        long total = 0;
        long pending = 0;
        long waiting = 0;
        long direct = 0;
        long allRooms = 0;
        long namedRooms = 0;
        List<StoragePurposeUsage> purposes = [];
        List<StorageMonthUsage> months = [];
        List<StorageHolderUsage> members = [];
        List<StorageHolderUsage> rooms = [];

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand command = new(StorageUsageSql.GetUsage, db.Connection, db.Transaction);
            _ = command.Parameters.AddWithValue(organizationId.Value);
            _ = command.Parameters.AddWithValue(callerId.Value);
            _ = command.Parameters.Add(new NpgsqlParameter
            {
                NpgsqlDbType = NpgsqlDbType.Timestamp,
                Value = DateTime.SpecifyKind(firstMonthUtc.UtcDateTime, DateTimeKind.Unspecified),
            });

            NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    int kind = reader.GetInt32(0);
                    long bytes = reader.GetInt64(5);
                    switch (kind)
                    {
                        case 1:
                            total = bytes;
                            pending = reader.GetInt64(6);
                            waiting = reader.GetInt64(7);
                            break;
                        case 2:
                            purposes.Add(new StoragePurposeUsage((StorageObjectPurpose)reader.GetInt32(3), bytes));
                            break;
                        case 3:
                            DateTime month = await reader.GetFieldValueAsync<DateTime>(4, ct).ConfigureAwait(false);
                            months.Add(new StorageMonthUsage(new DateTimeOffset(DateTime.SpecifyKind(month, DateTimeKind.Utc)), bytes));
                            break;
                        case 4:
                        case 5:
                            string name = await reader.ReadNullableStringAsync(2, ct).ConfigureAwait(false) ?? string.Empty;
                            (kind == 4 ? members : rooms).Add(new StorageHolderUsage(reader.GetGuid(1), name, bytes));
                            namedRooms += kind == 5 ? bytes : 0;
                            break;
                        case 6:
                            direct = bytes;
                            break;
                        default:
                            allRooms = bytes;
                            break;
                    }
                }
            }
        }

        return new StorageUsageFigures(total, pending, waiting, direct, allRooms - namedRooms, purposes, months, members, rooms);
    }

    /// <inheritdoc />
    public async Task<long?> GetLimitAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand command = new(StorageUsageSql.GetLimit, db.Connection, db.Transaction);
            _ = command.Parameters.AddWithValue(organizationId.Value);
            return await command.ExecuteScalarAsync(ct).ConfigureAwait(false) as long?;
        }
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetLimitAsync(
        OrganizationId organizationId,
        MemberId actorId,
        long? limitBytes,
        Func<long?, string> auditDetail,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(auditDetail);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            long? old;
            using (NpgsqlCommand read = new(StorageUsageSql.LockLimit, db.Connection, db.Transaction))
            {
                _ = read.Parameters.AddWithValue(organizationId.Value);
                NpgsqlDataReader reader = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return OpStatus.NotFound;
                    }

                    old = await reader.IsDBNullAsync(0, ct).ConfigureAwait(false) ? null : reader.GetInt64(0);
                }
            }

            if (old == limitBytes)
            {
                return OpStatus.Ok;
            }

            using (NpgsqlCommand update = new(StorageUsageSql.SetLimit, db.Connection, db.Transaction))
            {
                _ = update.Parameters.AddWithValue(organizationId.Value);
                _ = update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)limitBytes ?? DBNull.Value });
                _ = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await AuditLogWriter.InsertAuditLogAsync(
                db,
                organizationId,
                AuditLogEntry.Create(
                    organizationId,
                    actorId,
                    AuditAction.StorageLimitChanged,
                    nowUtc,
                    detailJson: auditDetail(old)),
                ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return OpStatus.Ok;
        }
    }
}
