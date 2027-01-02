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
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.StaffRecords;
using Nx.Infrastructure.Persistence.Identity.Audit;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Infrastructure.Persistence.Identity.Roles;

namespace Nx.Infrastructure.Persistence.Identity.StaffRecords;

/// <summary>
/// PostgreSQL <see cref="IStaffRecordStore"/> under forced RLS. A write locks the linked member, then the record, decides
/// and writes in one transaction.
/// </summary>
public sealed class PostgresStaffRecordStore : IStaffRecordStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresStaffRecordStore"/>.</summary>
    public PostgresStaffRecordStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public Task<StaffRecordAggregate?> ReadAsync(OrganizationId organizationId, Guid recordId, DateOnly today, CancellationToken ct = default)
        => StaffRecordSession.RunAsync(
            _dataSource,
            organizationId,
            async db =>
            {
                StaffRecordAggregate? found = await ReadAggregateAsync(db, organizationId, recordId, ct).ConfigureAwait(false);
                if (found is null)
                {
                    return null;
                }

                using NpgsqlCommand select = db.CreateCommand(StaffRecordSql.SelectMissing, organizationId.Value, recordId);
                select.AddValue(today);

                // No row: the record was deleted since it was read.
                return await select.ExecuteScalarAsync(ct).ConfigureAwait(false) is int missing
                    ? found with { Missing = (StaffMissingFields)missing }
                    : null;
            },
            ct);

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
        return StaffRecordSession.RunAsync<(OpStatus, Guid)>(
            _dataSource,
            organizationId,
            async db =>
            {
                string name;
                using (NpgsqlCommand account = db.CreateCommand(StaffRecordSql.LockAccountForRecord, organizationId.Value, accountMemberId))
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
                using (NpgsqlCommand existing = db.CreateCommand(StaffRecordSql.SelectByAccount, organizationId.Value, accountMemberId))
                {
                    if (await existing.ExecuteScalarAsync(ct).ConfigureAwait(false) is Guid found)
                    {
                        return (OpStatus.Ok, found);
                    }
                }

                using (NpgsqlCommand insert = db.CreateCommand(StaffRecordSql.InsertForAccount, organizationId.Value, recordId))
                {
                    insert.AddValue(accountMemberId);
                    insert.AddValue(name);
                    insert.AddValue(nowUtc);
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
        return StaffRecordSession.RunAsync<OpStatus?>(
            _dataSource,
            organizationId,
            async db =>
            {
                // Before any row, as an erasure does.
                if (!await PostgresOrganizationRoleStore.LockPermissionWritesFirstAsync(db, organizationId, decidedOn, ct).ConfigureAwait(false))
                {
                    return null;
                }

                using (NpgsqlCommand record = db.CreateCommand(StaffRecordSql.LockRecord, organizationId.Value, recordId))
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
                using (NpgsqlCommand link = db.CreateCommand(StaffRecordSql.LinkAccount, organizationId.Value, recordId))
                {
                    link.AddValue(member.Id.Value);
                    link.AddValue(member.CreatedAt);
                    _ = await link.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await AuditLogWriter.InsertAuditLogAsync(db, organizationId, recordAudit, ct).ConfigureAwait(false);
                await db.CommitAsync(ct).ConfigureAwait(false);
                return OpStatus.Ok;
            },
            ct,
            StaffRecordSession.TakenEmail,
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
        return StaffRecordSession.RunStatusAsync(
            _dataSource,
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
                    using NpgsqlCommand record = db.CreateCommand(StaffRecordSql.LockRecord, organizationId.Value, recordId);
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
                using (NpgsqlCommand delete = db.CreateCommand(StaffRecordSql.Delete, organizationId.Value, decision.Removed))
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
            ct,
            StaffRecordSession.TakenOrMissing);
    }

    /// <inheritdoc />
    public Task<OpStatus> CreateAsync(OrganizationId organizationId, StaffRecord record, AuditLogEntry audit, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(audit);
        return StaffRecordSession.RunStatusAsync(
            _dataSource,
            organizationId,
            async db =>
            {
                using NpgsqlCommand insert = db.CreateCommand(StaffRecordSql.Insert, organizationId.Value, record.Id);
                insert.AddValue(record.Name);
                insert.AddValue(nowUtc);
                insert.AddValue(record.Email);
                if (await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 1)
                {
                    await AuditLogWriter.InsertAuditLogAsync(db, organizationId, audit, ct).ConfigureAwait(false);
                    await db.CommitAsync(ct).ConfigureAwait(false);
                    return OpStatus.Ok;
                }

                using NpgsqlCommand existing = db.CreateCommand(StaffRecordSql.SelectNameAndEmail, organizationId.Value, record.Id);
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
            ct,
            StaffRecordSession.TakenOrMissing);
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
        return StaffRecordSession.RunStatusAsync(
            _dataSource,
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
                    using NpgsqlCommand insert = db.CreateCommand(StaffRecordSql.InsertKeyCheck, organizationId.Value);
                    insert.AddValue(check);
                    _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                if (decision.Audit is { } audit)
                {
                    await AuditLogWriter.InsertAuditLogAsync(db, organizationId, audit, ct).ConfigureAwait(false);
                }

                await db.CommitAsync(ct).ConfigureAwait(false);
                return OpStatus.Ok;
            },
            ct,
            StaffRecordSession.TakenOrMissing);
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
        return StaffRecordSession.RunStatusAsync(
            _dataSource,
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

                using (NpgsqlCommand unlink = db.CreateCommand(StaffRecordSql.ClearManager, organizationId.Value, recordId))
                {
                    unlink.AddValue(nowUtc);
                    _ = await unlink.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                using (NpgsqlCommand delete = db.CreateCommand(StaffRecordSql.Delete, organizationId.Value, recordId))
                {
                    _ = await delete.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await AuditLogWriter.InsertAuditLogAsync(db, organizationId, decision.Audit, ct).ConfigureAwait(false);
                await db.CommitAsync(ct).ConfigureAwait(false);
                return OpStatus.Ok;
            },
            ct,
            StaffRecordSession.TakenOrMissing);
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, StaffRecordAggregate? Record)> OpenAsync(
        OrganizationId organizationId,
        Guid recordId,
        Func<StaffRecordAggregate, StaffAuditDecision> decide,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(decide);
        return StaffRecordSession.RunAsync<(OpStatus, StaffRecordAggregate?)>(
            _dataSource,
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
        => StaffRecordSession.RunAsync(
            _dataSource,
            organizationId,
            async db =>
            {
                using NpgsqlCommand select = db.CreateCommand(StaffRecordSql.SelectRetention, organizationId.Value);
                return await select.ExecuteScalarAsync(ct).ConfigureAwait(false) as int? ?? 0;
            },
            ct);

    /// <inheritdoc />
    public Task SetRetentionMonthsAsync(OrganizationId organizationId, int months, Func<int, AuditLogEntry> audit, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        return StaffRecordSession.RunAsync(
            _dataSource,
            organizationId,
            async db =>
            {
                int before;
                using (NpgsqlCommand select = db.CreateCommand(StaffRecordSql.LockRetention, organizationId.Value))
                {
                    before = await select.ExecuteScalarAsync(ct).ConfigureAwait(false) as int? ?? 0;
                }

                if (before == months)
                {
                    return true;
                }

                using (NpgsqlCommand write = db.CreateCommand(months == 0 ? StaffRecordSql.DeleteRetention : StaffRecordSql.UpsertRetention, organizationId.Value))
                {
                    if (months != 0)
                    {
                        write.AddValue(months);
                    }

                    _ = await write.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await AuditLogWriter.InsertAuditLogAsync(db, organizationId, audit(before), ct).ConfigureAwait(false);
                await db.CommitAsync(ct).ConfigureAwait(false);
                return true;
            },
            ct);
    }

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

        using (NpgsqlCommand record = db.CreateCommand(StaffRecordSql.LockRecord, organizationId.Value, recordId))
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
        using NpgsqlCommand link = db.CreateCommand(StaffRecordSql.SelectLink, organizationId.Value, recordId);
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
        using NpgsqlCommand files = db.CreateCommand(StaffFileSql.CountOfRecord, organizationId.Value, recordId);
        bool hasFiles = await files.ExecuteScalarAsync(ct).ConfigureAwait(false) is int count && count > 0;
        using NpgsqlCommand manager = db.CreateCommand(StaffRecordSql.IsManager, organizationId.Value, recordId);
        bool isManager = await manager.ExecuteScalarAsync(ct).ConfigureAwait(false) is true;
        return new StaffMergeCandidate(aggregate, hasFiles, isManager);
    }

    private static async Task<bool> LockLiveMemberAsync(OrganizationDbSession db, OrganizationId organizationId, Guid memberId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = db.CreateCommand(StaffRecordSql.LockMember, organizationId.Value, memberId);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is false;
    }

    private static async Task UpdateAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        StaffRecord record,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        using NpgsqlCommand update = db.CreateCommand(StaffRecordSql.Update, organizationId.Value, record.Id);
        update.AddNullable(record.MemberId, NpgsqlDbType.Uuid);
        update.AddValue(record.Name);
        update.AddValue((short)record.Gender);
        update.AddNullable(record.BirthDate, NpgsqlDbType.Date);
        update.AddValue(record.Nationality);
        update.AddValue(record.Residence);
        update.AddValue(record.Phone);
        update.AddValue(record.EmergencyName);
        update.AddValue(record.EmergencyRelation);
        update.AddValue(record.EmergencyPhone);
        update.AddValue((short)record.PaperKind);
        _ = update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = (object?)record.IdNumber ?? DBNull.Value });
        update.AddNullable(record.IssueDate, NpgsqlDbType.Date);
        update.AddValue(record.IssuePlace);
        update.AddNullable(record.PaperExpiry, NpgsqlDbType.Date);
        update.AddValue(record.EmployeeCode);
        update.AddValue(record.Position);
        update.AddValue(record.Department);
        update.AddNullable(record.StartDate, NpgsqlDbType.Date);
        update.AddValue(record.Qualification);
        update.AddValue(record.SkillGrade);
        update.AddNullable(record.ManagerRecordId, NpgsqlDbType.Uuid);
        update.AddValue((short)record.SocialInsurance);
        update.AddNullable(record.SocialInsuranceSince, NpgsqlDbType.Date);
        _ = update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = (object?)record.TaxCode ?? DBNull.Value });
        update.AddValue(record.Bank);
        _ = update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = (object?)record.AccountNumber ?? DBNull.Value });
        update.AddNullable(record.LeavingDate, NpgsqlDbType.Date);
        update.AddValue(record.LeavingReason);
        update.AddValue(record.RemovableAsMistake);
        update.AddValue(record.Version + 1);
        update.AddValue(nowUtc);
        update.AddValue(record.Email);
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
            using NpgsqlCommand delete = db.CreateCommand(sql, organizationId.Value, recordId);
            delete.AddValue(row.RowId);
            _ = await delete.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return;
        }

        using NpgsqlCommand upsert = row switch
        {
            { Contract: not null } => db.CreateCommand(StaffRecordSql.UpsertContract, organizationId.Value, recordId),
            { Pay: not null } => db.CreateCommand(StaffRecordSql.UpsertPay, organizationId.Value, recordId),
            { Event: not null } => db.CreateCommand(StaffRecordSql.UpsertEvent, organizationId.Value, recordId),
            _ => db.CreateCommand(StaffRecordSql.UpsertYear, organizationId.Value, recordId),
        };
        upsert.AddValue(row.RowId);
        if (row.Contract is { } contract)
        {
            upsert.AddNullable(contract.ContractId, NpgsqlDbType.Uuid);
            upsert.AddValue((short)contract.Type);
            upsert.AddValue(contract.Number);
            upsert.AddValue(contract.SigningDate);
            upsert.AddNullable(contract.Expiry, NpgsqlDbType.Date);
        }
        else if (row.Pay is { } pay)
        {
            upsert.AddValue(pay.EffectiveDate);
            _ = upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = (object?)pay.Salary ?? DBNull.Value });
            upsert.AddValue(pay.PayGrade);
        }
        else if (row.Event is { } staffEvent)
        {
            upsert.AddValue((short)staffEvent.Kind);
            upsert.AddValue(staffEvent.Date);
            upsert.AddValue(staffEvent.Text);
        }
        else if (row.Year is { } year)
        {
            upsert.AddValue((short)year.Year);
            upsert.AddValue(year.DaysOffTenths);
            upsert.AddValue(year.OvertimeTenths);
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
        using (NpgsqlCommand select = db.CreateCommand(StaffRecordSql.SelectRecord, organizationId.Value, recordId))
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

        using NpgsqlCommand contractsSelect = db.CreateCommand(StaffRecordSql.SelectContracts, organizationId.Value, recordId);
        using NpgsqlCommand paySelect = db.CreateCommand(StaffRecordSql.SelectPay, organizationId.Value, recordId);
        using NpgsqlCommand eventsSelect = db.CreateCommand(StaffRecordSql.SelectEvents, organizationId.Value, recordId);
        using NpgsqlCommand yearsSelect = db.CreateCommand(StaffRecordSql.SelectYears, organizationId.Value, recordId);

        return new StaffRecordAggregate
        {
            Record = record,
            AccountName = accountName,
            ManagerName = managerName,
            LegalHold = legalHold,
            RetentionMonths = months,
            KeyCheck = keyCheck,
            Contracts = await contractsSelect.ReadListAsync(
                static r => new StaffContractRow(
                    r.GetGuid(0),
                    r.IsDBNull(1) ? null : r.GetGuid(1),
                    (StaffContractType)r.GetInt16(2),
                    r.GetString(3),
                    r.GetFieldValue<DateOnly>(4),
                    r.IsDBNull(5) ? null : r.GetFieldValue<DateOnly>(5)),
                ct).ConfigureAwait(false),
            Pay = await paySelect.ReadListAsync(
                static r => new StaffPayRowRecord(
                    r.GetGuid(0),
                    r.GetFieldValue<DateOnly>(1),
                    r.IsDBNull(2) ? null : r.GetFieldValue<byte[]>(2),
                    r.GetString(3)),
                ct).ConfigureAwait(false),
            Events = await eventsSelect.ReadListAsync(
                static r => new StaffEventRow(r.GetGuid(0), (StaffEventKind)r.GetInt16(1), r.GetFieldValue<DateOnly>(2), r.GetString(3)),
                ct).ConfigureAwait(false),
            Years = await yearsSelect.ReadListAsync(
                static r => new StaffYearRow(r.GetGuid(0), r.GetInt16(1), r.GetInt32(2), r.GetInt32(3)),
                ct).ConfigureAwait(false),
        };
    }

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
}
