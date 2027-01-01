// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Identity.Audit;

/// <summary>
/// PostgreSQL implementation of <see cref="IAuditLogReader"/> using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresAuditLogReader : IAuditLogReader
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresAuditLogReader"/>.</summary>
    public PostgresAuditLogReader(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<AuditLogPage> ListAuditLogAsync(
        OrganizationId organizationId,
        AuditLogQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        int clampedLimit = Math.Clamp(query.Limit, 1, 101);
        short[] actions = [.. query.Actions.Select(static action => (short)action)];
        OrganizationDbSession db = await OrganizationDbSession.OpenReadAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand rows = db.CreateFirstCommand(query.AfterId is null ? AuditLogSql.ListAuditLog : AuditLogSql.ListAuditLogNewer);
            AddFilters(rows.Parameters, organizationId, query, actions);
            _ = rows.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = (query.AfterId ?? query.BeforeId) is { } cursor ? cursor : DBNull.Value });
            _ = rows.Parameters.AddWithValue(clampedLimit);
            _ = rows.Parameters.AddWithValue((short)AuditTargetKind.Role);
            _ = rows.Parameters.AddWithValue((short)AuditTargetKind.OrganizationUnit);
            _ = rows.Parameters.AddWithValue((short)AuditTargetKind.Tag);
            _ = rows.Parameters.AddWithValue((short)AuditTargetKind.QuickReply);
            _ = rows.Parameters.AddWithValue((short)AuditTargetKind.StaffRecord);

            NpgsqlBatchCommand count = db.AddToFirstBatch(AuditLogSql.CountAuditLog);
            AddFilters(count.Parameters, organizationId, query, actions);
            _ = count.Parameters.AddWithValue((long)query.CountCap + 1);

            List<AuditLogListItem> items = [];
            long counted = 0;
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    items.Add(await IdentityDataReaderMapper.ReadAuditLogListItemAsync(reader, ct).ConfigureAwait(false));
                }

                if (await reader.NextResultAsync(ct).ConfigureAwait(false) && await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    counted = reader.GetInt64(0);
                }
            }

            if (query.AfterId is not null)
            {
                items.Reverse();
            }

            return new AuditLogPage(items, PageTotal.Of(counted, query.CountCap));
        }
    }

    // $1 to $9 of both statements.
    private static void AddFilters(NpgsqlParameterCollection parameters, OrganizationId organizationId, AuditLogQuery query, short[] actions)
    {
        _ = parameters.AddWithValue(organizationId.Value);
        _ = parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = query.ActorMemberId is { } actor ? actor.Value : DBNull.Value });
        _ = parameters.AddWithValue(actions);
        _ = parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = query.TargetMemberId is { } target ? target.Value : DBNull.Value });
        _ = parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = query.FromUtc is { } from ? from.UtcDateTime : DBNull.Value });
        _ = parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = query.ToUtc is { } to ? to.UtcDateTime : DBNull.Value });
        _ = parameters.AddWithValue(query.ShowStaffRecords);
        _ = parameters.AddWithValue((short)AuditAction.StaffRecordChanged);
        _ = parameters.AddWithValue(query.ShowFileLibrary);
    }
}
