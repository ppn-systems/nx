// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Abstractions.Persistence.Identity;
using Nx.Application.Identity.Members;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Common;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.StaffRecords;

namespace Nx.Application.Identity.StaffRecords;

/// <summary>
/// Staff records. The permission node alone decides, also for one's own record; deleting a record and changing the retention
/// term take an administrator's rank on top. Without a protector, or with one that does not open what was stored before,
/// records work and protected values answer <see cref="OpStatus.Unavailable"/>.
/// </summary>
public sealed partial class StaffRecordService : IStaffRecordService
{
    private readonly IStaffRecordStore _store;
    private readonly IStaffValueProtector? _protector;
    private readonly StaffRecordEditor _editor;
    private readonly MemberProvisioning _provisioning;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="StaffRecordService"/>.</summary>
    public StaffRecordService(
        IStaffRecordStore store,
        IStaffValueProtector? protector,
        MemberProvisioning provisioning,
        TimeProvider time,
        ILogger<StaffRecordService> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(provisioning);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _store = store;
        _protector = protector;
        _provisioning = provisioning;
        _time = time;
        _logger = logger;
        _editor = new StaffRecordEditor(protector, logger);
    }

    /// <inheritdoc />
    public async Task<StaffRecordOutcome> GetAsync(RequestContext context, Guid recordId, CancellationToken ct = default)
    {
        if (!StaffRecordAccess.MayRead(context))
        {
            return StaffRecordOutcome.Refused(OpStatus.Forbidden);
        }

        StaffRecordAggregate? found = await _store.ReadAsync(context.OrganizationId, recordId, this.Today(), ct).ConfigureAwait(false);
        return found is null
            ? StaffRecordOutcome.Refused(OpStatus.NotFound)
            : new StaffRecordOutcome(
                OpStatus.Ok,
                StaffRecordProtection.StateOf(_protector, _logger, context, found.KeyCheck),
                found,
                StaffRecordPolicy.IsRetentionOver(found.Record.LeavingDate, found.RetentionMonths, this.Today()));
    }

    /// <inheritdoc />
    public async Task<OpStatus> CreateAsync(RequestContext context, Guid recordId, string name, string email, CancellationToken ct = default)
    {
        if (!StaffRecordAccess.MayManage(context))
        {
            return OpStatus.Forbidden;
        }

        if (recordId == Guid.Empty
            || !StaffRecordPolicy.TryNormalizeText(name, StaffRecordPolicy.MaxName, multiline: false, out string normalized)
            || normalized.Length == 0
            || !StaffRecordEditor.TryNormalizeEmail(email, out string contact))
        {
            return OpStatus.Invalid;
        }

        DateTimeOffset now = _time.GetUtcNow();
        return await _store
            .CreateAsync(
                context.OrganizationId,
                new StaffRecord { Id = recordId, Name = normalized, Email = contact },
                StaffRecordAudit.Entry(context, AuditAction.StaffRecordCreated, recordId, null, now),
                now,
                ct)
            .ConfigureAwait(false);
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

    /// <inheritdoc />
    public async Task<(OpStatus Status, Guid RecordId)> EnsureAsync(
        RequestContext context,
        Guid accountMemberId,
        Guid recordId,
        CancellationToken ct = default)
    {
        if (!StaffRecordAccess.MayManage(context) || !context.Permissions.HasPermission(Permissions.OrganizationMemberRead))
        {
            return (OpStatus.Forbidden, Guid.Empty);
        }

        if (accountMemberId == Guid.Empty || recordId == Guid.Empty)
        {
            return (OpStatus.Invalid, Guid.Empty);
        }

        DateTimeOffset now = _time.GetUtcNow();
        return await _store
            .EnsureAsync(context.OrganizationId, accountMemberId, recordId, StaffRecordAudit.Entry(context, AuditAction.StaffRecordCreated, recordId, null, now), now, ct)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ProvisionMemberOutcome> GiveSignInAsync(
        RequestContext context,
        Guid recordId,
        long version,
        ProvisionMemberCommand account,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (!StaffRecordAccess.MayManage(context) || !context.Permissions.HasPermission(Permissions.OrganizationMemberCreate))
        {
            return new ProvisionMemberOutcome(OpStatus.Forbidden, default);
        }

        // Somebody who is to sign in has a password; without one there is no account, only the record.
        if (string.IsNullOrWhiteSpace(account.InitialPassword))
        {
            return new ProvisionMemberOutcome(OpStatus.Invalid, default);
        }

        return await _provisioning.CreateAsync(
            context,
            account,
            (member, assignments, audit, stamp) => _store.GiveSignInAsync(
                context.OrganizationId,
                recordId,
                version,
                member,
                assignments,
                audit,
                StaffRecordAudit.Entry(context, AuditAction.StaffRecordChanged, recordId, AuditDetail.StaffFieldsChanged(["account"]), member.CreatedAt),
                stamp,
                ct),
            ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, Guid RecordId)> MergeAsync(
        RequestContext context,
        Guid firstRecordId,
        long firstVersion,
        Guid secondRecordId,
        long secondVersion,
        CancellationToken ct = default)
    {
        // A record is deleted: the same rank as deleting one.
        if (!StaffRecordAccess.MayManage(context) || !context.Permissions.IsOrganizationAdminOrOwner)
        {
            return (OpStatus.Forbidden, Guid.Empty);
        }

        if (firstRecordId == Guid.Empty || secondRecordId == Guid.Empty || firstRecordId == secondRecordId)
        {
            return (OpStatus.Invalid, Guid.Empty);
        }

        DateTimeOffset now = _time.GetUtcNow();
        Guid kept = Guid.Empty;
        OpStatus status = await _store
            .MergeAsync(
                context.OrganizationId,
                (firstRecordId, firstVersion),
                (secondRecordId, secondVersion),
                (first, second) =>
                {
                    StaffMergeDecision decision = StaffRecordMerge.Merge(context, first, second, now);
                    kept = decision.Kept?.Id ?? Guid.Empty;
                    return decision;
                },
                now,
                ct)
            .ConfigureAwait(false);
        return (status, status == OpStatus.Ok ? kept : Guid.Empty);
    }

    /// <inheritdoc />
    public async Task<OpStatus> WriteAsync(
        RequestContext context,
        Guid recordId,
        long version,
        StaffWriteCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!StaffRecordAccess.MayManage(context))
        {
            return OpStatus.Forbidden;
        }

        DateTimeOffset now = _time.GetUtcNow();
        return await _store
            .WriteAsync(context.OrganizationId, recordId, version, current => _editor.Decide(context, current, command, now), now, ct)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<StaffRevealOutcome> RevealAsync(
        RequestContext context,
        Guid recordId,
        StaffProtectedField field,
        CancellationToken ct = default)
    {
        if (!StaffRecordAccess.MayReveal(context))
        {
            return StaffRevealOutcome.Refused(OpStatus.Forbidden);
        }

        if (field == StaffProtectedField.NotGiven || !Enum.IsDefined(field))
        {
            return StaffRevealOutcome.Refused(OpStatus.Invalid);
        }

        DateTimeOffset now = _time.GetUtcNow();
        (OpStatus status, StaffRecordAggregate? opened) = await _store
            .OpenAsync(
                context.OrganizationId,
                recordId,
                current =>
                {
                    if (StaffRecordProtection.StateOf(_protector, _logger, context, current.KeyCheck) != StaffProtectionState.Available)
                    {
                        return new StaffAuditDecision(OpStatus.Unavailable);
                    }

                    bool entered = field switch
                    {
                        StaffProtectedField.IdNumber => current.Record.IdNumber is not null,
                        StaffProtectedField.TaxCode => current.Record.TaxCode is not null,
                        StaffProtectedField.AccountNumber => current.Record.AccountNumber is not null,
                        StaffProtectedField.Salary => current.Pay.Any(static p => p.Salary is not null),
                        StaffProtectedField.NotGiven or _ => false,
                    };
                    return entered
                        ? new StaffAuditDecision(
                            OpStatus.Ok,
                            StaffRecordAudit.Entry(context, AuditAction.StaffValueRevealed, recordId, AuditDetail.StaffValueRevealed(FieldName(field)), now))
                        : new StaffAuditDecision(OpStatus.NotFound);
                },
                ct)
            .ConfigureAwait(false);

        // Decrypted only now, after the audit row is committed.
        if (status != OpStatus.Ok || opened is null || _protector is null)
        {
            return StaffRevealOutcome.Refused(status);
        }

        if (field == StaffProtectedField.Salary)
        {
            List<StaffOpenedSalary> salaries = [];
            foreach (StaffPayRowRecord row in opened.Pay)
            {
                if (row.Salary is null)
                {
                    continue;
                }

                string? text = _protector.Unprotect(context.OrganizationId, recordId, row.Id, field, row.Salary);
                bool readable = StaffRecordPolicy.TryReadSalary(text, out long amount);
                if (!readable)
                {
                    _logger.StaffValueUnreadable(context.OrganizationId.Value, recordId, (int)field);
                }

                salaries.Add(new StaffOpenedSalary(row.Id, readable ? amount : 0, readable));
            }

            return new StaffRevealOutcome(OpStatus.Ok, string.Empty, salaries);
        }

        byte[] blob = field switch
        {
            StaffProtectedField.IdNumber => opened.Record.IdNumber!,
            StaffProtectedField.TaxCode => opened.Record.TaxCode!,
            StaffProtectedField.AccountNumber or StaffProtectedField.Salary or StaffProtectedField.NotGiven or _ => opened.Record.AccountNumber!,
        };
        string? value = _protector.Unprotect(context.OrganizationId, recordId, Guid.Empty, field, blob);
        if (value is null)
        {
            _logger.StaffValueUnreadable(context.OrganizationId.Value, recordId, (int)field);
            return StaffRevealOutcome.Refused(OpStatus.Unavailable);
        }

        return new StaffRevealOutcome(OpStatus.Ok, value, []);
    }

    /// <inheritdoc />
    public async Task<OpStatus> DeleteAsync(RequestContext context, Guid recordId, long version, CancellationToken ct = default)
    {
        if (!StaffRecordAccess.MayManage(context) || !context.Permissions.IsOrganizationAdminOrOwner)
        {
            return OpStatus.Forbidden;
        }

        DateTimeOffset now = _time.GetUtcNow();
        DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
        return await _store
            .DeleteAsync(
                context.OrganizationId,
                recordId,
                version,
                (current, files) =>
                {
                    StaffRecord record = current.Record;
                    bool allowed = record.RemovableAsMistake
                        || StaffRecordPolicy.IsRetentionOver(record.LeavingDate, current.RetentionMonths, today);
                    return current.LegalHold || !allowed
                        ? new StaffAuditDecision(OpStatus.Conflict)
                        : new StaffAuditDecision(
                            OpStatus.Ok,
                            StaffRecordAudit.Entry(
                                context,
                                AuditAction.StaffRecordDeleted,
                                recordId,
                                AuditDetail.StaffRecordDeleted(StaffRecordPolicy.ToWireDate(record.LeavingDate), current.RetentionMonths, files),
                                now));
                },
                now,
                ct)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, int Months)> GetRetentionAsync(RequestContext context, CancellationToken ct = default)
        => StaffRecordAccess.MayRead(context)
            ? (OpStatus.Ok, await _store.GetRetentionMonthsAsync(context.OrganizationId, ct).ConfigureAwait(false))
            : (OpStatus.Forbidden, 0);

    /// <inheritdoc />
    public async Task<OpStatus> SetRetentionAsync(RequestContext context, int months, CancellationToken ct = default)
    {
        if (!StaffRecordAccess.MayManage(context) || !context.Permissions.IsOrganizationAdminOrOwner)
        {
            return OpStatus.Forbidden;
        }

        if (months is < 0 or > StaffRecordPolicy.MaxRetentionMonths)
        {
            return OpStatus.Invalid;
        }

        DateTimeOffset now = _time.GetUtcNow();
        await _store
            .SetRetentionMonthsAsync(
                context.OrganizationId,
                months,
                before => AuditLogEntry.Create(
                    context.OrganizationId,
                    context.MemberId,
                    AuditAction.StaffRetentionChanged,
                    now,
                    detailJson: AuditDetail.StaffRetentionChanged(before, months)),
                ct)
            .ConfigureAwait(false);
        return OpStatus.Ok;
    }

    private static string FieldName(StaffProtectedField field)
        => field switch
        {
            StaffProtectedField.IdNumber => "idNumber",
            StaffProtectedField.TaxCode => "taxCode",
            StaffProtectedField.AccountNumber => "accountNumber",
            StaffProtectedField.Salary or StaffProtectedField.NotGiven or _ => "salary",
        };

    private DateOnly Today() => DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime);
}
