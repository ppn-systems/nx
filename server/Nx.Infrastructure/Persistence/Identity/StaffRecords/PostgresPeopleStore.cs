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
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.StaffRecords;
using Nx.Infrastructure.Persistence.Identity.Members;

namespace Nx.Infrastructure.Persistence.Identity.StaffRecords;

/// <summary>PostgreSQL <see cref="IPeopleStore"/> under forced RLS.</summary>
public sealed class PostgresPeopleStore : IPeopleStore
{
    // What a person without a record lacks: every field of the legal minimum.
    private static readonly StaffMissingFields s_everyField = Enum.GetValues<StaffMissingFields>().Aggregate(static (all, field) => all | field);

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresPeopleStore"/>.</summary>
    public PostgresPeopleStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public Task<PeoplePage> ListPeopleAsync(OrganizationId organizationId, PeopleFilter filter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return StaffRecordSession.RunAsync(
            _dataSource,
            organizationId,
            async db =>
            {
                (List<PeopleRow> rows, bool hasMore) = await ReadPeopleAsync(db, organizationId, filter, ct).ConfigureAwait(false);
                IReadOnlyList<AdminMemberRow> accounts = filter.WithAccounts
                    ? await ReadAccountsAsync(db, organizationId, rows, filter.Now, ct).ConfigureAwait(false)
                    : [];
                using NpgsqlCommand check = StaffRecordSession.Command(db, StaffRecordSql.SelectKeyCheck, organizationId.Value);
                byte[]? keyCheck = await check.ExecuteScalarAsync(ct).ConfigureAwait(false) as byte[];
                PeoplePage page = new(rows, accounts, hasMore, keyCheck);
                if (!filter.Numbered)
                {
                    return page;
                }

                return page with
                {
                    Total = await CountPeopleAsync(db, organizationId, filter, ct).ConfigureAwait(false),
                    Departments = filter.AccountsOnly ? [] : await ReadDepartmentsAsync(db, organizationId, ct).ConfigureAwait(false),
                };
            },
            ct);
    }

    private static async Task<(List<PeopleRow> Rows, bool HasMore)> ReadPeopleAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        PeopleFilter filter,
        CancellationToken ct)
    {
        List<PeopleRow> rows = [];
        using NpgsqlCommand cmd = StaffRecordSession.Command(db, filter.Numbered ? StaffRecordSql.ListPeopleNumbered : StaffRecordSql.ListPeople, organizationId.Value);
        AddPeopleFilters(cmd, filter);
        if (filter.Numbered)
        {
            // One more than the page says whether another one follows.
            _ = cmd.Parameters.AddWithValue(filter.Offset + filter.PageSize + 1);
            _ = cmd.Parameters.AddWithValue(filter.Offset);
            _ = cmd.Parameters.AddWithValue(filter.Sort == PeopleSort.Department);
            _ = cmd.Parameters.AddWithValue(filter.Sort == PeopleSort.StartDate);
            _ = cmd.Parameters.AddWithValue(filter.Sort == PeopleSort.LastSignIn);
            _ = cmd.Parameters.AddWithValue(filter.Descending);
        }
        else
        {
            _ = cmd.Parameters.AddWithValue(filter.After?.SortName ?? string.Empty);
            _ = cmd.Parameters.Add(StaffRecordSession.Nullable(Given(filter.After?.RecordId ?? Guid.Empty), NpgsqlDbType.Uuid));
            _ = cmd.Parameters.Add(StaffRecordSession.Nullable(Given(filter.After?.AccountMemberId ?? Guid.Empty), NpgsqlDbType.Uuid));
            _ = cmd.Parameters.AddWithValue(filter.PageSize + 1);
        }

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
                Guid picture = await r.IsDBNullAsync(13, ct).ConfigureAwait(false) ? Guid.Empty : r.GetGuid(13);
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
                    filter.AccountsOnly ? StaffMissingFields.None : missing,
                    picture)
                {
                    StartDate = OptionalDate(r, 14),
                });
            }
        }

        return (rows, false);
    }

    // $1 is added by the command; $2 to $20 of the three statements of the list of people.
    private static void AddPeopleFilters(NpgsqlCommand cmd, PeopleFilter filter)
    {
        _ = cmd.Parameters.AddWithValue(filter.Search);
        _ = cmd.Parameters.AddWithValue(filter.Employment == StaffEmploymentFilter.Working);
        _ = cmd.Parameters.AddWithValue(filter.Today);
        _ = cmd.Parameters.AddWithValue(filter.Employment == StaffEmploymentFilter.Left);
        _ = cmd.Parameters.AddWithValue(filter.MissingOnly);
        _ = cmd.Parameters.AddWithValue(filter.ContractExpiringDays);
        _ = cmd.Parameters.AddWithValue(filter.RetentionOverOnly);
        _ = cmd.Parameters.AddWithValue((short)filter.SignIn);
        _ = cmd.Parameters.AddWithValue(filter.Now);
        _ = cmd.Parameters.AddWithValue(filter.AccountsWithoutRecord);
        _ = cmd.Parameters.AddWithValue(filter.ActiveAccountsOnly);
        _ = cmd.Parameters.AddWithValue(filter.WithEmail);
        _ = cmd.Parameters.Add(StaffRecordSession.Nullable(Given(filter.RecordId), NpgsqlDbType.Uuid));
        _ = cmd.Parameters.Add(StaffRecordSession.Nullable(Given(filter.AccountMemberId), NpgsqlDbType.Uuid));
        _ = cmd.Parameters.AddWithValue(SystemRoleCatalog.AdminPriority);
        _ = cmd.Parameters.AddWithValue(filter.AccountsOnly);
        _ = cmd.Parameters.AddWithValue(filter.Department);
        _ = cmd.Parameters.Add(StaffRecordSession.Nullable(Given(filter.RoleId), NpgsqlDbType.Uuid));
        _ = cmd.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid,
            Value = filter.AccountIds.Count == 0 ? DBNull.Value : filter.AccountIds.ToArray(),
        });
    }

    private static async Task<PageTotal> CountPeopleAsync(OrganizationDbSession db, OrganizationId organizationId, PeopleFilter filter, CancellationToken ct)
    {
        using NpgsqlCommand cmd = StaffRecordSession.Command(db, StaffRecordSql.CountPeople, organizationId.Value);
        AddPeopleFilters(cmd, filter);
        _ = cmd.Parameters.AddWithValue(filter.CountCap + 1);
        long counted = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is long value ? value : 0;
        return PageTotal.Of(counted, filter.CountCap);
    }

    private static async Task<IReadOnlyList<string>> ReadDepartmentsAsync(OrganizationDbSession db, OrganizationId organizationId, CancellationToken ct)
    {
        List<string> departments = [];
        using NpgsqlCommand cmd = StaffRecordSession.Command(db, StaffRecordSql.ListDepartments, organizationId.Value);
        NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (r.ConfigureAwait(false))
        {
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                departments.Add(r.GetString(0));
            }
        }

        return departments;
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
        using NpgsqlCommand cmd = StaffRecordSession.Command(db, MemberSql.ListMembersForAdmin, organizationId.Value);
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

    private static DateOnly? OptionalDate(NpgsqlDataReader r, int ordinal)
        => r.IsDBNull(ordinal) ? null : r.GetFieldValue<DateOnly>(ordinal);
}
