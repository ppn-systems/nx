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
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.StaffRecords;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Identity.StaffRecords;

/// <summary>
/// PostgreSQL <see cref="IStaffReminderStore"/> under forced RLS. What is due comes from the dates of the records; only what
/// was hidden is stored.
/// </summary>
public sealed class PostgresStaffReminderStore : IStaffReminderStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresStaffReminderStore"/>.</summary>
    public PostgresStaffReminderStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public Task<StaffReminderCounts> CountRemindersAsync(OrganizationId organizationId, DateOnly today, CancellationToken ct = default)
        => StaffRecordSession.RunAsync(
            _dataSource,
            organizationId,
            async db =>
            {
                Dictionary<StaffReminderKind, StaffReminderCount> found = [];
                using (NpgsqlCommand count = StaffRecordSession.Command(db, StaffRecordSql.CountReminders, organizationId.Value))
                {
                    _ = count.Parameters.AddWithValue(today);
                    NpgsqlDataReader r = await count.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    await using (r.ConfigureAwait(false))
                    {
                        while (await r.ReadAsync(ct).ConfigureAwait(false))
                        {
                            StaffReminderKind kind = (StaffReminderKind)r.GetInt16(0);
                            found[kind] = new StaffReminderCount(kind, r.GetInt32(1), r.GetInt32(2), r.GetInt32(3));
                        }
                    }
                }

                StaffReminderSilence silence = StaffReminderSilence.None;
                using (NpgsqlCommand select = StaffRecordSession.Command(db, StaffRecordSql.SelectReminderSilence, organizationId.Value))
                {
                    _ = select.Parameters.AddWithValue(today);
                    NpgsqlDataReader r = await select.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    await using (r.ConfigureAwait(false))
                    {
                        if (await r.ReadAsync(ct).ConfigureAwait(false) && r.GetBoolean(0))
                        {
                            silence = r.GetInt32(1) == 0 ? StaffReminderSilence.NoTerm
                                : r.GetBoolean(2) ? StaffReminderSilence.LegalHold
                                : StaffReminderSilence.None;
                        }
                    }
                }

                StaffReminderKind[] kinds = [StaffReminderKind.Contract, StaffReminderKind.Paper, StaffReminderKind.Retention];
                return new StaffReminderCounts(
                    [.. kinds.Select(k => found.GetValueOrDefault(k) ?? new StaffReminderCount(k, 0, 0, 0))],
                    silence);
            },
            ct);

    /// <inheritdoc />
    public Task<StaffReminderPage> ListRemindersAsync(OrganizationId organizationId, StaffReminderFilter filter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return StaffRecordSession.RunAsync(
            _dataSource,
            organizationId,
            async db =>
            {
                using NpgsqlCommand list = StaffRecordSession.Command(db, StaffRecordSql.ListReminders, organizationId.Value);
                _ = list.Parameters.AddWithValue(filter.Today);
                _ = list.Parameters.AddWithValue((short)filter.Kind);
                _ = list.Parameters.AddWithValue(filter.HiddenOnly);
                _ = list.Parameters.Add(StaffRecordSession.Nullable(filter.After?.Due, NpgsqlDbType.Date));
                _ = list.Parameters.Add(StaffRecordSession.Nullable(filter.After?.RecordId, NpgsqlDbType.Uuid));
                _ = list.Parameters.Add(StaffRecordSession.Nullable((short?)filter.After?.Kind, NpgsqlDbType.Smallint));
                _ = list.Parameters.AddWithValue(filter.PageSize + 1);
                List<StaffReminderRow> rows = await ReadRemindersAsync(list, ct).ConfigureAwait(false);
                bool hasMore = rows.Count > filter.PageSize;
                if (hasMore)
                {
                    rows.RemoveAt(rows.Count - 1);
                }

                return new StaffReminderPage(rows, hasMore);
            },
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> ChangeReminderAsync(
        OrganizationId organizationId,
        Guid recordId,
        StaffReminderKind kind,
        DateOnly today,
        Func<StaffReminderRow?, StaffReminderDecision> decide,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(decide);
        return StaffRecordSession.RunStatusAsync(
            _dataSource,
            organizationId,
            async db =>
            {
                // The record first: a deletion or a new date at the same moment is waited for.
                using (NpgsqlCommand record = StaffRecordSession.Command(db, StaffRecordSql.LockRecord, organizationId.Value, recordId))
                {
                    if (await record.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                    {
                        return OpStatus.NotFound;
                    }
                }

                StaffReminderRow? item;
                using (NpgsqlCommand select = StaffRecordSession.Command(db, StaffRecordSql.SelectReminder, organizationId.Value))
                {
                    _ = select.Parameters.AddWithValue(today);
                    _ = select.Parameters.AddWithValue(recordId);
                    _ = select.Parameters.AddWithValue((short)kind);
                    item = (await ReadRemindersAsync(select, ct).ConfigureAwait(false)).SingleOrDefault();
                }

                StaffReminderDecision decision = decide(item);
                if (decision.Status != OpStatus.Ok || decision.Audit is null || item is null)
                {
                    return decision.Status;
                }

                using (NpgsqlCommand write = StaffRecordSession.Command(
                    db,
                    decision.ReturnOn is null ? StaffRecordSql.ShowReminder : StaffRecordSql.HideReminder,
                    organizationId.Value,
                    recordId))
                {
                    _ = write.Parameters.AddWithValue((short)kind);
                    if (decision.ReturnOn is { } until)
                    {
                        _ = write.Parameters.AddWithValue(item.Due);
                        _ = write.Parameters.AddWithValue(until);
                    }

                    _ = await write.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await AuditLogWriter.InsertAuditLogAsync(db, organizationId, decision.Audit, ct).ConfigureAwait(false);
                await db.CommitAsync(ct).ConfigureAwait(false);
                return OpStatus.Ok;
            },
            ct,
            StaffRecordSession.TakenOrMissing);
    }

    private static async Task<List<StaffReminderRow>> ReadRemindersAsync(NpgsqlCommand command, CancellationToken ct)
    {
        List<StaffReminderRow> rows = [];
        NpgsqlDataReader r = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (r.ConfigureAwait(false))
        {
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                rows.Add(new StaffReminderRow(
                    r.GetGuid(0),
                    r.GetString(1),
                    r.GetString(2),
                    (StaffReminderKind)r.GetInt16(3),
                    r.GetBoolean(4),
                    await r.GetFieldValueAsync<DateOnly>(5, ct).ConfigureAwait(false),
                    await r.IsDBNullAsync(6, ct).ConfigureAwait(false) ? null : await r.GetFieldValueAsync<DateOnly>(6, ct).ConfigureAwait(false)));
            }
        }

        return rows;
    }
}
