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
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>
/// PostgreSQL <see cref="IStaffRecordStore"/> under forced RLS. A write locks the linked member, then the record, decides
/// and writes in one transaction. A <see cref="PostgresException"/> quotes row values, so only its SQLSTATE leaves here.
/// </summary>
public sealed class PostgresStaffRecordStore : IStaffRecordStore
{
    // What a person without a record lacks: every field of the legal minimum.
    private static readonly StaffMissingFields s_everyField = Enum.GetValues<StaffMissingFields>().Aggregate(static (all, field) => all | field);

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresStaffRecordStore"/>.</summary>
    public PostgresStaffRecordStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public Task<StaffListPage> ListAsync(OrganizationId organizationId, StaffListFilter filter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return this.InSessionAsync(
            organizationId,
            async db =>
            {
                List<StaffListRow> rows = [];
                bool hasMore = false;
                using (NpgsqlCommand cmd = Command(db, StaffRecordSql.List, organizationId.Value))
                {
                    _ = cmd.Parameters.AddWithValue(filter.Search);
                    _ = cmd.Parameters.AddWithValue(filter.Employment == StaffEmploymentFilter.Working);
                    _ = cmd.Parameters.AddWithValue(filter.Today);
                    _ = cmd.Parameters.AddWithValue(filter.Employment == StaffEmploymentFilter.Left);
                    _ = cmd.Parameters.AddWithValue(filter.AfterName);
                    _ = cmd.Parameters.Add(Nullable(filter.AfterRecordId == Guid.Empty ? (Guid?)null : filter.AfterRecordId, NpgsqlDbType.Uuid));
                    _ = cmd.Parameters.AddWithValue(filter.MissingOnly);
                    _ = cmd.Parameters.AddWithValue(filter.ContractExpiringDays);
                    _ = cmd.Parameters.AddWithValue(filter.RetentionOverOnly);
                    _ = cmd.Parameters.AddWithValue(filter.PageSize + 1);
                    NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    await using (r.ConfigureAwait(false))
                    {
                        while (await r.ReadAsync(ct).ConfigureAwait(false))
                        {
                            if (rows.Count == filter.PageSize)
                            {
                                hasMore = true;
                                break;
                            }

                            rows.Add(new StaffListRow(
                                r.GetGuid(0),
                                r.GetString(1),
                                r.GetString(2),
                                r.GetString(3),
                                r.GetString(4),
                                r.GetString(5),
                                OptionalDate(r, 6),
                                OptionalDate(r, 7),
                                r.GetBoolean(8),
                                OptionalDate(r, 9),
                                (StaffMissingFields)r.GetInt32(10)));
                        }
                    }
                }

                using NpgsqlCommand check = Command(db, StaffRecordSql.SelectKeyCheck, organizationId.Value);
                byte[]? keyCheck = await check.ExecuteScalarAsync(ct).ConfigureAwait(false) as byte[];
                return new StaffListPage(rows, hasMore, keyCheck);
            },
            ct);
    }

    /// <inheritdoc />
    public Task<StaffRecordAggregate?> ReadAsync(OrganizationId organizationId, Guid recordId, DateOnly today, CancellationToken ct = default)
        => this.InSessionAsync(
            organizationId,
            async db =>
            {
                StaffRecordAggregate? found = await ReadAggregateAsync(db, organizationId, recordId, ct).ConfigureAwait(false);
                if (found is null)
                {
                    return null;
                }

                using NpgsqlCommand select = Command(db, StaffRecordSql.SelectMissing, organizationId.Value, recordId);
                _ = select.Parameters.AddWithValue(today);

                // No row: the record was deleted since it was read.
                return await select.ExecuteScalarAsync(ct).ConfigureAwait(false) is int missing
                    ? found with { Missing = (StaffMissingFields)missing }
                    : null;
            },
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<StaffAccountLink>> FindByAccountsAsync(OrganizationId organizationId, Guid[] accountMemberIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(accountMemberIds);
        return this.InSessionAsync<IReadOnlyList<StaffAccountLink>>(
            organizationId,
            async db =>
            {
                List<StaffAccountLink> links = [];
                using NpgsqlCommand select = Command(db, StaffRecordSql.SelectByAccounts, organizationId.Value);
                _ = select.Parameters.AddWithValue(accountMemberIds);
                NpgsqlDataReader r = await select.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (r.ConfigureAwait(false))
                {
                    while (await r.ReadAsync(ct).ConfigureAwait(false))
                    {
                        links.Add(new StaffAccountLink(r.GetGuid(0), r.GetGuid(1)));
                    }
                }

                return links;
            },
            ct);
    }

    /// <inheritdoc />
    public Task<PeoplePage> ListPeopleAsync(OrganizationId organizationId, PeopleFilter filter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return this.InSessionAsync(
            organizationId,
            async db =>
            {
                (List<PeopleRow> rows, bool hasMore) = await ReadPeopleAsync(db, organizationId, filter, ct).ConfigureAwait(false);
                IReadOnlyList<AdminMemberRow> accounts = filter.WithAccounts
                    ? await ReadAccountsAsync(db, organizationId, rows, filter.Now, ct).ConfigureAwait(false)
                    : [];
                using NpgsqlCommand check = Command(db, StaffRecordSql.SelectKeyCheck, organizationId.Value);
                byte[]? keyCheck = await check.ExecuteScalarAsync(ct).ConfigureAwait(false) as byte[];
                return new PeoplePage(rows, accounts, hasMore, keyCheck);
            },
            ct);
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, Guid RecordId)> EnsureAsync(
        OrganizationId organizationId,
        Guid accountMemberId,
        Guid recordId,
        AuditLogEntry audit,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        return this.InSessionAsync<(OpStatus, Guid)>(
            organizationId,
            async db =>
            {
                string name;
                using (NpgsqlCommand account = Command(db, StaffRecordSql.LockAccountForRecord, organizationId.Value, accountMemberId))
                {
                    NpgsqlDataReader r = await account.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    await using (r.ConfigureAwait(false))
                    {
                        if (!await r.ReadAsync(ct).ConfigureAwait(false) || r.GetBoolean(0))
                        {
                            return (OpStatus.NotFound, Guid.Empty);
                        }

                        name = r.GetString(1);
                    }
                }

                // Under the lock: whoever made or joined a record for this account has committed.
                using (NpgsqlCommand existing = Command(db, StaffRecordSql.SelectByAccount, organizationId.Value, accountMemberId))
                {
                    if (await existing.ExecuteScalarAsync(ct).ConfigureAwait(false) is Guid found)
                    {
                        return (OpStatus.Ok, found);
                    }
                }

                using (NpgsqlCommand insert = Command(db, StaffRecordSql.InsertForAccount, organizationId.Value, recordId))
                {
                    _ = insert.Parameters.AddWithValue(accountMemberId);
                    _ = insert.Parameters.AddWithValue(name);
                    _ = insert.Parameters.AddWithValue(nowUtc);
                    if (await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 0)
                    {
                        return (OpStatus.Conflict, Guid.Empty);
                    }
                }

                await AuditLogWriter.InsertAuditLogAsync(db, organizationId, audit, ct).ConfigureAwait(false);
                await db.CommitAsync(ct).ConfigureAwait(false);
                return (OpStatus.Ok, recordId);
            },
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus?> GiveSignInAsync(
        OrganizationId organizationId,
        Guid recordId,
        long expectedVersion,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        AuditLogEntry memberAudit,
        AuditLogEntry recordAudit,
        RoleCatalogStamp decidedOn,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(roleAssignments);
        ArgumentNullException.ThrowIfNull(memberAudit);
        ArgumentNullException.ThrowIfNull(recordAudit);
        return this.InSessionAsync<OpStatus?>(
            organizationId,
            async db =>
            {
                // Before any row, as an erasure does.
                if (!await PostgresOrganizationRoleStore.LockPermissionWritesFirstAsync(db, organizationId, decidedOn, ct).ConfigureAwait(false))
                {
                    return null;
                }

                using (NpgsqlCommand record = Command(db, StaffRecordSql.LockRecord, organizationId.Value, recordId))
                {
                    NpgsqlDataReader r = await record.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    await using (r.ConfigureAwait(false))
                    {
                        if (!await r.ReadAsync(ct).ConfigureAwait(false))
                        {
                            return OpStatus.NotFound;
                        }

                        if (!await r.IsDBNullAsync(0, ct).ConfigureAwait(false))
                        {
                            return OpStatus.Conflict;
                        }

                        if (r.GetInt64(1) != expectedVersion)
                        {
                            return OpStatus.Stale;
                        }
                    }
                }

                await PostgresMemberCredentialStore
                    .InsertMemberAsync(db, organizationId, member, roleAssignments, memberAudit, ct)
                    .ConfigureAwait(false);
                using (NpgsqlCommand link = Command(db, StaffRecordSql.LinkAccount, organizationId.Value, recordId))
                {
                    _ = link.Parameters.AddWithValue(member.Id.Value);
                    _ = link.Parameters.AddWithValue(member.CreatedAt);
                    _ = await link.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await AuditLogWriter.InsertAuditLogAsync(db, organizationId, recordAudit, ct).ConfigureAwait(false);
                await db.CommitAsync(ct).ConfigureAwait(false);
                return OpStatus.Ok;
            },
            ct,
            deferred: true);
    }

    /// <inheritdoc />
    public Task<OpStatus> MergeAsync(
        OrganizationId organizationId,
        (Guid RecordId, long Version) first,
        (Guid RecordId, long Version) second,
        Func<StaffMergeCandidate, StaffMergeCandidate, StaffMergeDecision> decide,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(decide);
        return this.InSessionAsync(
            organizationId,
            async db =>
            {
                // The accounts first, then the records, both in id order.
                Guid? firstLink = await ReadLinkAsync(db, organizationId, first.RecordId, ct).ConfigureAwait(false);
                Guid? secondLink = await ReadLinkAsync(db, organizationId, second.RecordId, ct).ConfigureAwait(false);
                foreach (Guid member in new[] { firstLink, secondLink }.OfType<Guid>().Order())
                {
                    _ = await LockLiveMemberAsync(db, organizationId, member, ct).ConfigureAwait(false);
                }

                bool stale = false;
                foreach ((Guid recordId, long version, Guid? link) in new (Guid RecordId, long Version, Guid? Link)[]
                {
                    (first.RecordId, first.Version, firstLink),
                    (second.RecordId, second.Version, secondLink),
                }.OrderBy(static r => r.RecordId))
                {
                    using NpgsqlCommand record = Command(db, StaffRecordSql.LockRecord, organizationId.Value, recordId);
                    NpgsqlDataReader r = await record.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    await using (r.ConfigureAwait(false))
                    {
                        if (!await r.ReadAsync(ct).ConfigureAwait(false))
                        {
                            return OpStatus.NotFound;
                        }

                        Guid? linkedNow = await r.IsDBNullAsync(0, ct).ConfigureAwait(false) ? null : r.GetGuid(0);
                        stale |= linkedNow != link || r.GetInt64(1) != version;
                    }
                }

                if (stale)
                {
                    return OpStatus.Stale;
                }

                StaffMergeDecision decision = decide(
                    await ReadCandidateAsync(db, organizationId, first.RecordId, ct).ConfigureAwait(false),
                    await ReadCandidateAsync(db, organizationId, second.RecordId, ct).ConfigureAwait(false));
                if (decision.Status != OpStatus.Ok || decision.Kept is not { } kept || decision.Audits is not { } audits)
                {
                    return decision.Status;
                }

                // The one that goes first: the account may move from it, and a record holds an account alone.
                using (NpgsqlCommand delete = Command(db, StaffRecordSql.Delete, organizationId.Value, decision.Removed))
                {
                    _ = await delete.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                if (decision.KeptChanged)
                {
                    await UpdateAsync(db, organizationId, kept, nowUtc, ct).ConfigureAwait(false);
                }

                foreach (AuditLogEntry audit in audits)
                {
                    await AuditLogWriter.InsertAuditLogAsync(db, organizationId, audit, ct).ConfigureAwait(false);
                }

                await db.CommitAsync(ct).ConfigureAwait(false);
                return OpStatus.Ok;
            },
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> CreateAsync(OrganizationId organizationId, StaffRecord record, AuditLogEntry audit, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(audit);
        return this.InSessionAsync(
            organizationId,
            async db =>
            {
                using NpgsqlCommand insert = Command(db, StaffRecordSql.Insert, organizationId.Value, record.Id);
                _ = insert.Parameters.AddWithValue(record.Name);
                _ = insert.Parameters.AddWithValue(nowUtc);
                _ = insert.Parameters.AddWithValue(record.Email);
                if (await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 1)
                {
                    await AuditLogWriter.InsertAuditLogAsync(db, organizationId, audit, ct).ConfigureAwait(false);
                    await db.CommitAsync(ct).ConfigureAwait(false);
                    return OpStatus.Ok;
                }

                using NpgsqlCommand existing = Command(db, StaffRecordSql.SelectNameAndEmail, organizationId.Value, record.Id);
                NpgsqlDataReader r = await existing.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (r.ConfigureAwait(false))
                {
                    // The same request again, after a lost answer, is done; another one under this id is not.
                    return await r.ReadAsync(ct).ConfigureAwait(false)
                        && string.Equals(r.GetString(0), record.Name, StringComparison.Ordinal)
                        && string.Equals(r.GetString(1), record.Email, StringComparison.Ordinal)
                        ? OpStatus.Ok
                        : OpStatus.Conflict;
                }
            },
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> WriteAsync(
        OrganizationId organizationId,
        Guid recordId,
        long expectedVersion,
        Func<StaffRecordAggregate, StaffWriteDecision> decide,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(decide);
        return this.InSessionAsync(
            organizationId,
            async db =>
            {
                (OpStatus locked, StaffRecordAggregate? current) = await LockAsync(db, organizationId, recordId, expectedVersion, ct).ConfigureAwait(false);
                if (current is null)
                {
                    return locked;
                }

                StaffWriteDecision decision = decide(current);
                if (decision.Status != OpStatus.Ok || decision.Record is not { } record)
                {
                    return decision.Status;
                }

                if (record.MemberId is { } linked && linked != current.Record.MemberId
                    && !await LockLiveMemberAsync(db, organizationId, linked, ct).ConfigureAwait(false))
                {
                    return OpStatus.NotFound;
                }

                await UpdateAsync(db, organizationId, record with { Version = current.Record.Version }, nowUtc, ct).ConfigureAwait(false);
                if (decision.Row is { } row)
                {
                    await WriteRowAsync(db, organizationId, recordId, row, ct).ConfigureAwait(false);
                }

                if (decision.KeyCheck is { } check)
                {
                    using NpgsqlCommand insert = Command(db, StaffRecordSql.InsertKeyCheck, organizationId.Value);
                    _ = insert.Parameters.AddWithValue(check);
                    _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                if (decision.Audit is { } audit)
                {
                    await AuditLogWriter.InsertAuditLogAsync(db, organizationId, audit, ct).ConfigureAwait(false);
                }

                await db.CommitAsync(ct).ConfigureAwait(false);
                return OpStatus.Ok;
            },
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteAsync(
        OrganizationId organizationId,
        Guid recordId,
        long expectedVersion,
        Func<StaffRecordAggregate, IReadOnlyList<StaffFileKind>, StaffAuditDecision> decide,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(decide);
        return this.InSessionAsync(
            organizationId,
            async db =>
            {
                (OpStatus locked, StaffRecordAggregate? current) = await LockAsync(db, organizationId, recordId, expectedVersion, ct).ConfigureAwait(false);
                if (current is null)
                {
                    return locked;
                }

                // Before the decision, which names them; a refusal commits nothing.
                List<(Guid FileId, StaffFileKind Kind)> files = await PostgresStaffFileStore
                    .RemoveOfRecordAsync(db, organizationId, recordId, StaffFileSql.DeleteOfRecord, nowUtc, ct)
                    .ConfigureAwait(false);

                StaffAuditDecision decision = decide(current, [.. files.Select(f => f.Kind)]);
                if (decision.Status != OpStatus.Ok || decision.Audit is null)
                {
                    return decision.Status;
                }

                using (NpgsqlCommand unlink = Command(db, StaffRecordSql.ClearManager, organizationId.Value, recordId))
                {
                    _ = unlink.Parameters.AddWithValue(nowUtc);
                    _ = await unlink.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                using (NpgsqlCommand delete = Command(db, StaffRecordSql.Delete, organizationId.Value, recordId))
                {
                    _ = await delete.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await AuditLogWriter.InsertAuditLogAsync(db, organizationId, decision.Audit, ct).ConfigureAwait(false);
                await db.CommitAsync(ct).ConfigureAwait(false);
                return OpStatus.Ok;
            },
            ct);
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, StaffRecordAggregate? Record)> OpenAsync(
        OrganizationId organizationId,
        Guid recordId,
        Func<StaffRecordAggregate, StaffAuditDecision> decide,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(decide);
        return this.InSessionAsync<(OpStatus, StaffRecordAggregate?)>(
            organizationId,
            async db =>
            {
                StaffRecordAggregate? current = await ReadAggregateAsync(db, organizationId, recordId, ct).ConfigureAwait(false);
                if (current is null)
                {
                    return (OpStatus.NotFound, null);
                }

                StaffAuditDecision decision = decide(current);
                if (decision.Status != OpStatus.Ok || decision.Audit is null)
                {
                    return (decision.Status, null);
                }

                await AuditLogWriter.InsertAuditLogAsync(db, organizationId, decision.Audit, ct).ConfigureAwait(false);
                await db.CommitAsync(ct).ConfigureAwait(false);
                return (OpStatus.Ok, current);
            },
            ct);
    }

    /// <inheritdoc />
    public Task<int> GetRetentionMonthsAsync(OrganizationId organizationId, CancellationToken ct = default)
        => this.InSessionAsync(
            organizationId,
            async db =>
            {
                using NpgsqlCommand select = Command(db, StaffRecordSql.SelectRetention, organizationId.Value);
                return await select.ExecuteScalarAsync(ct).ConfigureAwait(false) as int? ?? 0;
            },
            ct);

    /// <inheritdoc />
    public Task SetRetentionMonthsAsync(OrganizationId organizationId, int months, Func<int, AuditLogEntry> audit, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        return this.InSessionAsync(
            organizationId,
            async db =>
            {
                int before;
                using (NpgsqlCommand select = Command(db, StaffRecordSql.LockRetention, organizationId.Value))
                {
                    before = await select.ExecuteScalarAsync(ct).ConfigureAwait(false) as int? ?? 0;
                }

                if (before == months)
                {
                    return true;
                }

                using (NpgsqlCommand write = Command(db, months == 0 ? StaffRecordSql.DeleteRetention : StaffRecordSql.UpsertRetention, organizationId.Value))
                {
                    if (months != 0)
                    {
                        _ = write.Parameters.AddWithValue(months);
                    }

                    _ = await write.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await AuditLogWriter.InsertAuditLogAsync(db, organizationId, audit(before), ct).ConfigureAwait(false);
                await db.CommitAsync(ct).ConfigureAwait(false);
                return true;
            },
            ct);
    }

    private static NpgsqlCommand Command(OrganizationDbSession db, string sql, Guid organizationId, Guid? recordId = null)
    {
        NpgsqlCommand cmd = new(sql, db.Connection, db.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId);
        if (recordId is { } id)
        {
            _ = cmd.Parameters.AddWithValue(id);
        }

        return cmd;
    }

    private static NpgsqlParameter Nullable<T>(T? value, NpgsqlDbType type)
        where T : struct
        => new() { NpgsqlDbType = type, Value = value is { } v ? v : DBNull.Value };

    private static NpgsqlParameter Nullable(byte[]? value, NpgsqlDbType type)
        => new() { NpgsqlDbType = type, Value = (object?)value ?? DBNull.Value };

    // The member first, then the record: the order of an erasure. A link that changed between the two reads is a change.
    private static async Task<(OpStatus Status, StaffRecordAggregate? Record)> LockAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        Guid recordId,
        long expectedVersion,
        CancellationToken ct)
    {
        Guid? linked = await ReadLinkAsync(db, organizationId, recordId, ct).ConfigureAwait(false);

        if (linked is { } member)
        {
            _ = await LockLiveMemberAsync(db, organizationId, member, ct).ConfigureAwait(false);
        }

        using (NpgsqlCommand record = Command(db, StaffRecordSql.LockRecord, organizationId.Value, recordId))
        {
            NpgsqlDataReader r = await record.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (r.ConfigureAwait(false))
            {
                if (!await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    return (OpStatus.NotFound, null);
                }

                Guid? linkedNow = await r.IsDBNullAsync(0, ct).ConfigureAwait(false) ? null : r.GetGuid(0);
                if (linkedNow != linked || r.GetInt64(1) != expectedVersion)
                {
                    return (OpStatus.Stale, null);
                }
            }
        }

        return (OpStatus.Ok, await ReadAggregateAsync(db, organizationId, recordId, ct).ConfigureAwait(false));
    }

    private static async Task<Guid?> ReadLinkAsync(OrganizationDbSession db, OrganizationId organizationId, Guid recordId, CancellationToken ct)
    {
        using NpgsqlCommand link = Command(db, StaffRecordSql.SelectLink, organizationId.Value, recordId);
        return await link.ExecuteScalarAsync(ct).ConfigureAwait(false) as Guid?;
    }

    private static async Task<StaffMergeCandidate> ReadCandidateAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        Guid recordId,
        CancellationToken ct)
    {
        StaffRecordAggregate aggregate = await ReadAggregateAsync(db, organizationId, recordId, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("A locked staff record is gone.");
        using NpgsqlCommand files = Command(db, StaffFileSql.CountOfRecord, organizationId.Value, recordId);
        bool hasFiles = await files.ExecuteScalarAsync(ct).ConfigureAwait(false) is int count && count > 0;
        using NpgsqlCommand manager = Command(db, StaffRecordSql.IsManager, organizationId.Value, recordId);
        bool isManager = await manager.ExecuteScalarAsync(ct).ConfigureAwait(false) is true;
        return new StaffMergeCandidate(aggregate, hasFiles, isManager);
    }

    private static async Task<(List<PeopleRow> Rows, bool HasMore)> ReadPeopleAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        PeopleFilter filter,
        CancellationToken ct)
    {
        List<PeopleRow> rows = [];
        using NpgsqlCommand cmd = Command(db, StaffRecordSql.ListPeople, organizationId.Value);
        _ = cmd.Parameters.AddWithValue(filter.Search);
        _ = cmd.Parameters.AddWithValue(filter.Employment == StaffEmploymentFilter.Working);
        _ = cmd.Parameters.AddWithValue(filter.Today);
        _ = cmd.Parameters.AddWithValue(filter.Employment == StaffEmploymentFilter.Left);
        _ = cmd.Parameters.AddWithValue(filter.After?.SortName ?? string.Empty);
        _ = cmd.Parameters.Add(Nullable(Given(filter.After?.RecordId ?? Guid.Empty), NpgsqlDbType.Uuid));
        _ = cmd.Parameters.Add(Nullable(Given(filter.After?.AccountMemberId ?? Guid.Empty), NpgsqlDbType.Uuid));
        _ = cmd.Parameters.AddWithValue(filter.MissingOnly);
        _ = cmd.Parameters.AddWithValue(filter.ContractExpiringDays);
        _ = cmd.Parameters.AddWithValue(filter.RetentionOverOnly);
        _ = cmd.Parameters.AddWithValue(filter.PageSize + 1);
        _ = cmd.Parameters.AddWithValue((short)filter.SignIn);
        _ = cmd.Parameters.AddWithValue(filter.Now);
        _ = cmd.Parameters.AddWithValue(filter.AccountsWithoutRecord);
        _ = cmd.Parameters.AddWithValue(filter.ActiveAccountsOnly);
        _ = cmd.Parameters.AddWithValue(filter.WithEmail);
        _ = cmd.Parameters.Add(Nullable(Given(filter.RecordId), NpgsqlDbType.Uuid));
        _ = cmd.Parameters.Add(Nullable(Given(filter.AccountMemberId), NpgsqlDbType.Uuid));
        _ = cmd.Parameters.AddWithValue(SystemRoleCatalog.AdminPriority);
        NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (r.ConfigureAwait(false))
        {
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                if (rows.Count == filter.PageSize)
                {
                    return (rows, true);
                }

                Guid recordId = await r.IsDBNullAsync(0, ct).ConfigureAwait(false) ? Guid.Empty : r.GetGuid(0);
                Guid accountId = await r.IsDBNullAsync(1, ct).ConfigureAwait(false) ? Guid.Empty : r.GetGuid(1);
                StaffMissingFields missing = await r.IsDBNullAsync(12, ct).ConfigureAwait(false) ? s_everyField : (StaffMissingFields)r.GetInt32(12);
                rows.Add(new PeopleRow(
                    recordId,
                    accountId,
                    r.GetString(2),
                    r.GetString(3),
                    r.GetString(4),
                    r.GetString(5),
                    r.GetString(6),
                    r.GetString(7),
                    r.GetString(8),
                    r.GetString(9),
                    OptionalDate(r, 10),
                    OptionalDate(r, 11),
                    missing));
            }
        }

        return (rows, false);
    }

    private static async Task<IReadOnlyList<AdminMemberRow>> ReadAccountsAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        List<PeopleRow> people,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        Guid[] ids = [.. people.Select(static p => p.AccountMemberId).Where(static id => id != Guid.Empty)];
        if (ids.Length == 0)
        {
            return [];
        }

        List<AdminMemberRow> rows = [];
        using NpgsqlCommand cmd = Command(db, MemberSql.ListMembersForAdmin, organizationId.Value);
        _ = cmd.Parameters.AddWithValue(nowUtc);
        _ = cmd.Parameters.AddWithValue(ids.Length);
        _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Uuid, ids);
        NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (r.ConfigureAwait(false))
        {
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                rows.Add(await IdentityDataReaderMapper.ReadAdminMemberRowAsync(r, ct).ConfigureAwait(false));
            }
        }

        return rows;
    }

    private static Guid? Given(Guid id) => id == Guid.Empty ? null : id;

    private static async Task<bool> LockLiveMemberAsync(OrganizationDbSession db, OrganizationId organizationId, Guid memberId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = Command(db, StaffRecordSql.LockMember, organizationId.Value, memberId);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is false;
    }

    private static async Task UpdateAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        StaffRecord record,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        using NpgsqlCommand update = Command(db, StaffRecordSql.Update, organizationId.Value, record.Id);
        _ = update.Parameters.Add(Nullable(record.MemberId, NpgsqlDbType.Uuid));
        _ = update.Parameters.AddWithValue(record.Name);
        _ = update.Parameters.AddWithValue((short)record.Gender);
        _ = update.Parameters.Add(Nullable(record.BirthDate, NpgsqlDbType.Date));
        _ = update.Parameters.AddWithValue(record.Nationality);
        _ = update.Parameters.AddWithValue(record.Residence);
        _ = update.Parameters.AddWithValue(record.Phone);
        _ = update.Parameters.AddWithValue(record.EmergencyName);
        _ = update.Parameters.AddWithValue(record.EmergencyRelation);
        _ = update.Parameters.AddWithValue(record.EmergencyPhone);
        _ = update.Parameters.AddWithValue((short)record.PaperKind);
        _ = update.Parameters.Add(Nullable(record.IdNumber, NpgsqlDbType.Bytea));
        _ = update.Parameters.Add(Nullable(record.IssueDate, NpgsqlDbType.Date));
        _ = update.Parameters.AddWithValue(record.IssuePlace);
        _ = update.Parameters.Add(Nullable(record.PaperExpiry, NpgsqlDbType.Date));
        _ = update.Parameters.AddWithValue(record.EmployeeCode);
        _ = update.Parameters.AddWithValue(record.Position);
        _ = update.Parameters.AddWithValue(record.Department);
        _ = update.Parameters.Add(Nullable(record.StartDate, NpgsqlDbType.Date));
        _ = update.Parameters.AddWithValue(record.Qualification);
        _ = update.Parameters.AddWithValue(record.SkillGrade);
        _ = update.Parameters.Add(Nullable(record.ManagerRecordId, NpgsqlDbType.Uuid));
        _ = update.Parameters.AddWithValue((short)record.SocialInsurance);
        _ = update.Parameters.Add(Nullable(record.SocialInsuranceSince, NpgsqlDbType.Date));
        _ = update.Parameters.Add(Nullable(record.TaxCode, NpgsqlDbType.Bytea));
        _ = update.Parameters.AddWithValue(record.Bank);
        _ = update.Parameters.Add(Nullable(record.AccountNumber, NpgsqlDbType.Bytea));
        _ = update.Parameters.Add(Nullable(record.LeavingDate, NpgsqlDbType.Date));
        _ = update.Parameters.AddWithValue(record.LeavingReason);
        _ = update.Parameters.AddWithValue(record.RemovableAsMistake);
        _ = update.Parameters.AddWithValue(record.Version + 1);
        _ = update.Parameters.AddWithValue(nowUtc);
        _ = update.Parameters.AddWithValue(record.Email);
        _ = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task WriteRowAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        Guid recordId,
        StaffRowWrite row,
        CancellationToken ct)
    {
        if (row.Delete)
        {
            string sql = row.Kind switch
            {
                StaffRowKind.Contract => StaffRecordSql.DeleteContract,
                StaffRowKind.Pay => StaffRecordSql.DeletePay,
                StaffRowKind.Event => StaffRecordSql.DeleteEvent,
                StaffRowKind.Year => StaffRecordSql.DeleteYear,
                StaffRowKind.NotGiven or _ => throw new InvalidOperationException("No row kind."),
            };
            using NpgsqlCommand delete = Command(db, sql, organizationId.Value, recordId);
            _ = delete.Parameters.AddWithValue(row.RowId);
            _ = await delete.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return;
        }

        using NpgsqlCommand upsert = row switch
        {
            { Contract: not null } => Command(db, StaffRecordSql.UpsertContract, organizationId.Value, recordId),
            { Pay: not null } => Command(db, StaffRecordSql.UpsertPay, organizationId.Value, recordId),
            { Event: not null } => Command(db, StaffRecordSql.UpsertEvent, organizationId.Value, recordId),
            _ => Command(db, StaffRecordSql.UpsertYear, organizationId.Value, recordId),
        };
        _ = upsert.Parameters.AddWithValue(row.RowId);
        if (row.Contract is { } contract)
        {
            _ = upsert.Parameters.Add(Nullable(contract.ContractId, NpgsqlDbType.Uuid));
            _ = upsert.Parameters.AddWithValue((short)contract.Type);
            _ = upsert.Parameters.AddWithValue(contract.Number);
            _ = upsert.Parameters.AddWithValue(contract.SigningDate);
            _ = upsert.Parameters.Add(Nullable(contract.Expiry, NpgsqlDbType.Date));
        }
        else if (row.Pay is { } pay)
        {
            _ = upsert.Parameters.AddWithValue(pay.EffectiveDate);
            _ = upsert.Parameters.Add(Nullable(pay.Salary, NpgsqlDbType.Bytea));
            _ = upsert.Parameters.AddWithValue(pay.PayGrade);
        }
        else if (row.Event is { } staffEvent)
        {
            _ = upsert.Parameters.AddWithValue((short)staffEvent.Kind);
            _ = upsert.Parameters.AddWithValue(staffEvent.Date);
            _ = upsert.Parameters.AddWithValue(staffEvent.Text);
        }
        else if (row.Year is { } year)
        {
            _ = upsert.Parameters.AddWithValue((short)year.Year);
            _ = upsert.Parameters.AddWithValue(year.DaysOffTenths);
            _ = upsert.Parameters.AddWithValue(year.OvertimeTenths);
        }

        _ = await upsert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<StaffRecordAggregate?> ReadAggregateAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        Guid recordId,
        CancellationToken ct)
    {
        StaffRecord record;
        string accountName;
        string managerName;
        bool legalHold;
        int months;
        byte[]? keyCheck;
        using (NpgsqlCommand select = Command(db, StaffRecordSql.SelectRecord, organizationId.Value, recordId))
        {
            NpgsqlDataReader r = await select.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (r.ConfigureAwait(false))
            {
                if (!await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                record = ReadRecord(r, recordId);
                accountName = r.GetString(31);
                managerName = r.GetString(32);
                legalHold = r.GetBoolean(33);
                months = r.GetInt32(34);
                keyCheck = OptionalBytes(r, 35);
            }
        }

        return new StaffRecordAggregate
        {
            Record = record,
            AccountName = accountName,
            ManagerName = managerName,
            LegalHold = legalHold,
            RetentionMonths = months,
            KeyCheck = keyCheck,
            Contracts = await ReadRowsAsync(
                db,
                StaffRecordSql.SelectContracts,
                organizationId,
                recordId,
                static r => new StaffContractRow(
                    r.GetGuid(0),
                    r.IsDBNull(1) ? null : r.GetGuid(1),
                    (StaffContractType)r.GetInt16(2),
                    r.GetString(3),
                    r.GetFieldValue<DateOnly>(4),
                    r.IsDBNull(5) ? null : r.GetFieldValue<DateOnly>(5)),
                ct).ConfigureAwait(false),
            Pay = await ReadRowsAsync(
                db,
                StaffRecordSql.SelectPay,
                organizationId,
                recordId,
                static r => new StaffPayRowRecord(
                    r.GetGuid(0),
                    r.GetFieldValue<DateOnly>(1),
                    r.IsDBNull(2) ? null : r.GetFieldValue<byte[]>(2),
                    r.GetString(3)),
                ct).ConfigureAwait(false),
            Events = await ReadRowsAsync(
                db,
                StaffRecordSql.SelectEvents,
                organizationId,
                recordId,
                static r => new StaffEventRow(r.GetGuid(0), (StaffEventKind)r.GetInt16(1), r.GetFieldValue<DateOnly>(2), r.GetString(3)),
                ct).ConfigureAwait(false),
            Years = await ReadRowsAsync(
                db,
                StaffRecordSql.SelectYears,
                organizationId,
                recordId,
                static r => new StaffYearRow(r.GetGuid(0), r.GetInt16(1), r.GetInt32(2), r.GetInt32(3)),
                ct).ConfigureAwait(false),
        };
    }

    private static DateOnly? OptionalDate(NpgsqlDataReader r, int ordinal)
        => r.IsDBNull(ordinal) ? null : r.GetFieldValue<DateOnly>(ordinal);

    private static byte[]? OptionalBytes(NpgsqlDataReader r, int ordinal)
        => r.IsDBNull(ordinal) ? null : r.GetFieldValue<byte[]>(ordinal);

    private static StaffRecord ReadRecord(NpgsqlDataReader r, Guid recordId)
        => new()
        {
            Id = recordId,
            MemberId = r.IsDBNull(0) ? null : r.GetGuid(0),
            Name = r.GetString(1),
            Gender = (MemberGender)r.GetInt16(2),
            BirthDate = r.IsDBNull(3) ? null : r.GetFieldValue<DateOnly>(3),
            Nationality = r.GetString(4),
            Residence = r.GetString(5),
            Phone = r.GetString(6),
            EmergencyName = r.GetString(7),
            EmergencyRelation = r.GetString(8),
            EmergencyPhone = r.GetString(9),
            PaperKind = (StaffPaperKind)r.GetInt16(10),
            IdNumber = r.IsDBNull(11) ? null : r.GetFieldValue<byte[]>(11),
            IssueDate = r.IsDBNull(12) ? null : r.GetFieldValue<DateOnly>(12),
            IssuePlace = r.GetString(13),
            PaperExpiry = r.IsDBNull(14) ? null : r.GetFieldValue<DateOnly>(14),
            EmployeeCode = r.GetString(15),
            Position = r.GetString(16),
            Department = r.GetString(17),
            StartDate = r.IsDBNull(18) ? null : r.GetFieldValue<DateOnly>(18),
            Qualification = r.GetString(19),
            SkillGrade = r.GetString(20),
            ManagerRecordId = r.IsDBNull(21) ? null : r.GetGuid(21),
            SocialInsurance = (StaffSocialInsurance)r.GetInt16(22),
            SocialInsuranceSince = r.IsDBNull(23) ? null : r.GetFieldValue<DateOnly>(23),
            TaxCode = r.IsDBNull(24) ? null : r.GetFieldValue<byte[]>(24),
            Bank = r.GetString(25),
            AccountNumber = r.IsDBNull(26) ? null : r.GetFieldValue<byte[]>(26),
            LeavingDate = r.IsDBNull(27) ? null : r.GetFieldValue<DateOnly>(27),
            LeavingReason = r.GetString(28),
            RemovableAsMistake = r.GetBoolean(29),
            Version = r.GetInt64(30),
            Email = r.GetString(36),
        };

    private static async Task<IReadOnlyList<T>> ReadRowsAsync<T>(
        OrganizationDbSession db,
        string sql,
        OrganizationId organizationId,
        Guid recordId,
        Func<NpgsqlDataReader, T> read,
        CancellationToken ct)
    {
        List<T> rows = [];
        using NpgsqlCommand select = Command(db, sql, organizationId.Value, recordId);
        NpgsqlDataReader r = await select.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (r.ConfigureAwait(false))
        {
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                rows.Add(read(r));
            }
        }

        return rows;
    }

    // deferred: the work sends the first command itself, together with the tenant pin.
    private async Task<T> InSessionAsync<T>(
        OrganizationId organizationId,
        Func<OrganizationDbSession, Task<T>> work,
        CancellationToken ct,
        bool deferred = false)
    {
        try
        {
            OrganizationDbSession db = deferred
                ? await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false)
                : await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                return await work(db).ConfigureAwait(false);
            }
        }
        catch (PostgresException ex) when (typeof(T) == typeof(OpStatus?) && PostgresMemberCredentialStore.IsTakenEmail(ex))
        {
            return (T)(object)OpStatus.Conflict;
        }
        catch (PostgresException ex) when (typeof(T) == typeof(OpStatus)
            && ex.SqlState is PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation)
        {
            // A code, account or year that is taken, or a manager that is not there.
            return (T)(object)(ex.SqlState == PostgresErrorCodes.UniqueViolation ? OpStatus.Conflict : OpStatus.NotFound);
        }
        catch (PostgresException ex)
        {
            throw new InvalidOperationException($"A staff record statement failed with SQLSTATE {ex.SqlState}.");
        }
    }
}
