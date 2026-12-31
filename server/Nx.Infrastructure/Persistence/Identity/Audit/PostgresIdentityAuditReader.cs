// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Identity.Audit;

/// <summary>
/// PostgreSQL implementation of <see cref="IIdentityAuditReader"/> using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresIdentityAuditReader : IIdentityAuditReader
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresIdentityAuditReader"/>.</summary>
    public PostgresIdentityAuditReader(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuditLogListItem>> ListAuditLogAsync(
        OrganizationId organizationId,
        AuditLogQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        int clampedLimit = Math.Clamp(query.Limit, 1, 101);
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(AuditLogSql.ListAuditLog);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = query.ActorMemberId is { } actor ? actor.Value : DBNull.Value });
            _ = first.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)query.Action });
            _ = first.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = query.TargetMemberId is { } target ? target.Value : DBNull.Value });
            _ = first.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = query.FromUtc is { } from ? from.UtcDateTime : DBNull.Value });
            _ = first.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = query.ToUtc is { } to ? to.UtcDateTime : DBNull.Value });
            _ = first.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = query.BeforeId is { } before ? before : DBNull.Value });
            _ = first.Parameters.AddWithValue(clampedLimit);
            _ = first.Parameters.AddWithValue((short)AuditTargetKind.Role);
            _ = first.Parameters.AddWithValue((short)AuditTargetKind.OrganizationUnit);
            _ = first.Parameters.AddWithValue((short)AuditTargetKind.Tag);
            _ = first.Parameters.AddWithValue((short)AuditTargetKind.QuickReply);
            _ = first.Parameters.AddWithValue(query.ShowStaffRecords);
            _ = first.Parameters.AddWithValue((short)AuditTargetKind.StaffRecord);
            _ = first.Parameters.AddWithValue((short)AuditAction.StaffRecordChanged);
            _ = first.Parameters.AddWithValue(query.ShowFileLibrary);

            List<AuditLogListItem> items = [];
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    items.Add(await IdentityDataReaderMapper.ReadAuditLogListItemAsync(reader, ct).ConfigureAwait(false));
                }
            }

            return items;
        }
    }
}
