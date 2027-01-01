// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Storage;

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
    public async Task<StorageAdmissionSum> GetAdmissionSumAsync(
        OrganizationId organizationId,
        DateTimeOffset pendingSinceUtc,
        CancellationToken ct = default)
    {
        long stored = 0;
        List<StoragePendingUpload> pending = [];
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand command = new(StorageUsageSql.GetAdmissionSum, db.Connection, db.Transaction);
            _ = command.Parameters.AddWithValue(organizationId.Value);
            _ = command.Parameters.AddWithValue(pendingSinceUtc.ToUniversalTime());
            NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    if (await reader.IsDBNullAsync(0, ct).ConfigureAwait(false))
                    {
                        stored = reader.GetInt64(1);
                        continue;
                    }

                    pending.Add(new StoragePendingUpload(
                        new MemberId(reader.GetGuid(0)),
                        reader.GetInt64(1),
                        await reader.GetFieldValueAsync<DateTimeOffset>(2, ct).ConfigureAwait(false)));
                }
            }
        }

        return new StorageAdmissionSum(stored, pending);
    }

    /// <inheritdoc />
    public async Task<StorageUsageSums> GetUsageAsync(
        OrganizationId organizationId,
        DateTimeOffset firstMonthUtc,
        CancellationToken ct = default)
    {
        long total = 0;
        long pending = 0;
        long waiting = 0;
        long direct = 0;
        List<StoragePurposeUsage> purposes = [];
        List<StorageMonthUsage> months = [];
        List<StorageHolderSum> members = [];
        List<StorageHolderSum> rooms = [];

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand command = new(StorageUsageSql.GetUsage, db.Connection, db.Transaction);
            _ = command.Parameters.AddWithValue(organizationId.Value);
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
                    long bytes = reader.GetInt64(4);
                    switch (reader.GetInt32(0))
                    {
                        case 1:
                            total = bytes;
                            pending = reader.GetInt64(5);
                            waiting = reader.GetInt64(6);
                            break;
                        case 2:
                            purposes.Add(new StoragePurposeUsage((StorageObjectPurpose)reader.GetInt32(2), bytes));
                            break;
                        case 3:
                            DateTime month = await reader.GetFieldValueAsync<DateTime>(3, ct).ConfigureAwait(false);
                            months.Add(new StorageMonthUsage(new DateTimeOffset(DateTime.SpecifyKind(month, DateTimeKind.Utc)), bytes));
                            break;
                        case 4:
                            members.Add(new StorageHolderSum(reader.GetGuid(1), bytes));
                            break;
                        case 5:
                            rooms.Add(new StorageHolderSum(reader.GetGuid(1), bytes));
                            break;
                        default:
                            direct = bytes;
                            break;
                    }
                }
            }
        }

        return new StorageUsageSums(total, pending, waiting, direct, purposes, months, members, rooms);
    }

    /// <inheritdoc />
    public async Task<StorageHolderNames> GetHolderNamesAsync(
        OrganizationId organizationId,
        MemberId callerId,
        IReadOnlyList<Guid> memberIds,
        IReadOnlyList<Guid> roomIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);
        ArgumentNullException.ThrowIfNull(roomIds);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand members = new(StorageUsageSql.GetMemberNames, db.Connection, db.Transaction);
            _ = members.Parameters.AddWithValue(organizationId.Value);
            _ = members.Parameters.AddWithValue(memberIds.ToArray());
            Dictionary<Guid, string> memberNames = await ReadNamesAsync(members, ct).ConfigureAwait(false);

            using NpgsqlCommand rooms = new(StorageUsageSql.GetRoomNames, db.Connection, db.Transaction);
            _ = rooms.Parameters.AddWithValue(organizationId.Value);
            _ = rooms.Parameters.AddWithValue(callerId.Value);
            _ = rooms.Parameters.AddWithValue(roomIds.ToArray());
            return new StorageHolderNames(memberNames, await ReadNamesAsync(rooms, ct).ConfigureAwait(false));
        }
    }

    private static async Task<Dictionary<Guid, string>> ReadNamesAsync(NpgsqlCommand command, CancellationToken ct)
    {
        Dictionary<Guid, string> names = [];
        NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                names[reader.GetGuid(0)] = await reader.ReadNullableStringAsync(1, ct).ConfigureAwait(false) ?? string.Empty;
            }
        }

        return names;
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
