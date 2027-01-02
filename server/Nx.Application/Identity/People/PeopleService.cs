// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.People;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Abstractions.Persistence.Identity;
using Nx.Application.Identity.StaffRecords;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Common;
using Nx.Domain.Identity.People;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.StaffRecords;

namespace Nx.Application.Identity.People;

/// <summary>
/// The one list of people: staff records, for whom the staff record node lets read them, and accounts, as far as the member
/// rights of the caller reach.
/// </summary>
public sealed class PeopleService : IPeopleService
{
    private readonly IPeopleStore _store;
    private readonly IStaffValueProtector? _protector;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="PeopleService"/>.</summary>
    public PeopleService(
        IPeopleStore store,
        IStaffValueProtector? protector,
        TimeProvider time,
        ILogger<PeopleService> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _store = store;
        _protector = protector;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<PeopleOutcome> ListPeopleAsync(RequestContext context, PeopleQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        // What the caller sees of accounts: what the member search shows with the read node, and everything with the right
        // to the administrative list. Without the node for records the answer holds accounts alone.
        bool readsRecords = StaffRecordAccess.MayRead(context);
        bool readsMembers = context.Permissions.HasPermission(Permissions.OrganizationMemberRead);
        if (!readsRecords && !readsMembers)
        {
            return PeopleOutcome.Refused(OpStatus.Forbidden);
        }

        bool administers = readsMembers
            && (context.Permissions.HasPermission(Permissions.OrganizationMemberUpdate)
                || context.Permissions.HasPermission(Permissions.OrganizationMemberDisable));

        bool hasCursor = query.AfterName.Length > 0 || query.AfterRecordId != Guid.Empty || query.AfterAccountId != Guid.Empty;
        if (!PageWindow.TryCreate(query.Page, query.Limit, hasCursor, out PageWindow window)
            || !StaffRecordPolicy.TryNormalizeText(query.Search, StaffRecordPolicy.MaxText, multiline: false, out string search)
            || !StaffRecordPolicy.TryNormalizeText(query.Department, StaffRecordPolicy.MaxText, multiline: false, out string department)
            || !Enum.IsDefined(query.Employment)
            || !Enum.IsDefined(query.SignIn)
            || !Enum.IsDefined(query.Sort)
            || (!window.IsNumbered && (query.Sort != PeopleSort.Name || query.Descending))
            || query.ContractExpiringDays is < 0 or > StaffRecordPolicy.MaxExpiringDays
            || query.AfterName.Contains('\0', StringComparison.Ordinal)
            || (query.RecordId != Guid.Empty && query.AccountMemberId != Guid.Empty)
            || (query.AccountIds.Count > 0 && !AsksForTheAccountsAlone(query, search, department, hasCursor)))
        {
            return PeopleOutcome.Refused(OpStatus.Invalid);
        }

        // Refused rather than answered with nobody, or without the filter: either answer would be taken for the one asked.
        if ((query.SignIn is not (PeopleSignInFilter.All or PeopleSignInFilter.NoSignIn)
                && (!administers
                    || (query.SignIn == PeopleSignInFilter.Elevated && !context.Permissions.HasPermission(Permissions.OrganizationRoleRead))))
            || (query.RoleId != Guid.Empty && (!administers || !context.Permissions.HasPermission(Permissions.OrganizationRoleRead)))
            || (query.Sort == PeopleSort.LastSignIn && !administers)
            || (!readsRecords && AsksAboutRecords(query, department)))
        {
            return PeopleOutcome.Refused(OpStatus.Forbidden);
        }

        bool one = query.RecordId != Guid.Empty || query.AccountMemberId != Guid.Empty;
        bool named = query.AccountIds.Count > 0;
        PeopleCursor? after = one || (query.AfterRecordId == Guid.Empty && query.AfterAccountId == Guid.Empty)
            ? null
            : new PeopleCursor(query.AfterName, query.AfterRecordId, query.AfterRecordId == Guid.Empty ? query.AfterAccountId : Guid.Empty);
        int size = window.IsNumbered
            ? window.Limit
            : named ? PeopleQuery.MaxAccountIds
            : query.Limit <= 0 ? StaffRecordPolicy.PageSize : Math.Min(query.Limit, PageWindow.MaxLimit);
        DateTimeOffset now = _time.GetUtcNow();
        PeopleFilter filter = new(
            one ? string.Empty : search,
            one ? StaffEmploymentFilter.All : query.Employment,
            !one && query.MissingOnly,
            one ? 0 : query.ContractExpiringDays,
            !one && query.RetentionOverOnly,
            one ? PeopleSignInFilter.All : query.SignIn,
            query.RecordId,
            query.AccountMemberId,
            after,
            AccountsWithoutRecord: readsMembers,
            ActiveAccountsOnly: !administers,
            WithEmail: readsMembers,
            WithAccounts: administers,
            DateOnly.FromDateTime(now.UtcDateTime),
            now,
            size)
        {
            AccountsOnly = !readsRecords,
            Department = one ? string.Empty : department,
            RoleId = one ? Guid.Empty : query.RoleId,
            AccountIds = named ? [.. query.AccountIds.Distinct()] : [],
            Numbered = window.IsNumbered,
            Offset = window.Offset,
            Sort = query.Sort,
            Descending = query.Descending,
        };
        PeoplePage page = await _store.ListPeopleAsync(context.OrganizationId, filter, ct).ConfigureAwait(false);
        return new PeopleOutcome(
            OpStatus.Ok,
            readsRecords ? StaffRecordProtection.StateOf(_protector, _logger, context, page.KeyCheck) : StaffProtectionState.Unknown,
            page.Rows,
            page.Accounts,
            page.HasMore)
        {
            Total = page.Total,
            Departments = page.Departments,
        };
    }

    // Named accounts come with nothing else: no filter, page, cursor, order or single id.
    private static bool AsksForTheAccountsAlone(PeopleQuery query, string search, string department, bool hasCursor)
        => query.AccountIds.Count <= PeopleQuery.MaxAccountIds
            && search.Length == 0
            && department.Length == 0
            && query.Employment == StaffEmploymentFilter.All
            && !query.MissingOnly
            && query.ContractExpiringDays == 0
            && !query.RetentionOverOnly
            && query.SignIn == PeopleSignInFilter.All
            && query.RoleId == Guid.Empty
            && query.RecordId == Guid.Empty
            && query.AccountMemberId == Guid.Empty
            && query.Page == 0
            && query.Sort == PeopleSort.Name
            && !query.Descending
            && !hasCursor;

    private static bool AsksAboutRecords(PeopleQuery query, string department)
        => query.MissingOnly
            || query.ContractExpiringDays != 0
            || query.RetentionOverOnly
            || query.Employment != StaffEmploymentFilter.All
            || query.SignIn == PeopleSignInFilter.NoSignIn
            || query.RecordId != Guid.Empty
            || query.AfterRecordId != Guid.Empty
            || department.Length > 0
            || query.Sort is PeopleSort.Department or PeopleSort.StartDate;
}
