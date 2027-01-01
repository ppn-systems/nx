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
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Common;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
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
    }

    /// <inheritdoc />
    public async Task<StaffRecordOutcome> GetAsync(RequestContext context, Guid recordId, CancellationToken ct = default)
    {
        if (!MayRead(context))
        {
            return StaffRecordOutcome.Refused(OpStatus.Forbidden);
        }

        StaffRecordAggregate? found = await _store.ReadAsync(context.OrganizationId, recordId, this.Today(), ct).ConfigureAwait(false);
        return found is null
            ? StaffRecordOutcome.Refused(OpStatus.NotFound)
            : new StaffRecordOutcome(
                OpStatus.Ok,
                this.Protection(context, found.KeyCheck),
                found,
                StaffRecordPolicy.IsRetentionOver(found.Record.LeavingDate, found.RetentionMonths, this.Today()));
    }

    /// <inheritdoc />
    public async Task<OpStatus> CreateAsync(RequestContext context, Guid recordId, string name, string email, CancellationToken ct = default)
    {
        if (!MayManage(context))
        {
            return OpStatus.Forbidden;
        }

        if (recordId == Guid.Empty
            || !StaffRecordPolicy.TryNormalizeText(name, StaffRecordPolicy.MaxName, multiline: false, out string normalized)
            || normalized.Length == 0
            || !TryNormalizeEmail(email, out string contact))
        {
            return OpStatus.Invalid;
        }

        DateTimeOffset now = _time.GetUtcNow();
        return await _store
            .CreateAsync(
                context.OrganizationId,
                new StaffRecord { Id = recordId, Name = normalized, Email = contact },
                Audit(context, AuditAction.StaffRecordCreated, recordId, null, now),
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
        bool readsRecords = MayRead(context);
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
            readsRecords ? this.Protection(context, page.KeyCheck) : StaffProtectionState.Unknown,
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
        if (!MayManage(context) || !context.Permissions.HasPermission(Permissions.OrganizationMemberRead))
        {
            return (OpStatus.Forbidden, Guid.Empty);
        }

        if (accountMemberId == Guid.Empty || recordId == Guid.Empty)
        {
            return (OpStatus.Invalid, Guid.Empty);
        }

        DateTimeOffset now = _time.GetUtcNow();
        return await _store
            .EnsureAsync(context.OrganizationId, accountMemberId, recordId, Audit(context, AuditAction.StaffRecordCreated, recordId, null, now), now, ct)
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
        if (!MayManage(context) || !context.Permissions.HasPermission(Permissions.OrganizationMemberCreate))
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
                Audit(context, AuditAction.StaffRecordChanged, recordId, AuditDetail.StaffFieldsChanged(["account"]), member.CreatedAt),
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
        if (!MayManage(context) || !context.Permissions.IsOrganizationAdminOrOwner)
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
                    StaffMergeDecision decision = Merge(context, first, second, now);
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
        if (!MayManage(context))
        {
            return OpStatus.Forbidden;
        }

        DateTimeOffset now = _time.GetUtcNow();
        return await _store
            .WriteAsync(context.OrganizationId, recordId, version, current => this.Decide(context, current, command, now), now, ct)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<StaffRevealOutcome> RevealAsync(
        RequestContext context,
        Guid recordId,
        StaffProtectedField field,
        CancellationToken ct = default)
    {
        if (!MayRead(context) || !context.Permissions.HasPermission(Permissions.StaffRecordReveal))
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
                    if (this.Protection(context, current.KeyCheck) != StaffProtectionState.Available)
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
                            Audit(context, AuditAction.StaffValueRevealed, recordId, AuditDetail.StaffValueRevealed(FieldName(field)), now))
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
        if (!MayManage(context) || !context.Permissions.IsOrganizationAdminOrOwner)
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
                            Audit(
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
        => MayRead(context)
            ? (OpStatus.Ok, await _store.GetRetentionMonthsAsync(context.OrganizationId, ct).ConfigureAwait(false))
            : (OpStatus.Forbidden, 0);

    /// <inheritdoc />
    public async Task<OpStatus> SetRetentionAsync(RequestContext context, int months, CancellationToken ct = default)
    {
        if (!MayManage(context) || !context.Permissions.IsOrganizationAdminOrOwner)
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

    private static bool MayRead(RequestContext context) => context.Permissions.HasPermission(Permissions.StaffRecordRead);

    // Managing works only together with reading.
    private static bool MayManage(RequestContext context)
        => MayRead(context) && context.Permissions.HasPermission(Permissions.StaffRecordManage);

    // The record is the target, never a member: everybody who reads the audit log would learn whose record it was.
    private static AuditLogEntry Audit(RequestContext context, AuditAction action, Guid recordId, string? detail, DateTimeOffset now)
        => AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            action,
            now,
            detailJson: detail,
            targetKind: AuditTargetKind.StaffRecord,
            targetId: recordId);

    // Nothing entered but the name and the contact e-mail, no row, no file, nobody's manager. An account is not "entered":
    // the record that stays takes it over.
    private static bool IsEmpty(StaffMergeCandidate candidate)
    {
        StaffRecordAggregate a = candidate.Aggregate;
        StaffRecord r = a.Record;
        StaffRecord blank = new()
        {
            Id = r.Id,
            MemberId = r.MemberId,
            Name = r.Name,
            Email = r.Email,
            Version = r.Version,
        };
        return r.RemovableAsMistake && r == blank
            && a.Contracts.Count == 0 && a.Pay.Count == 0 && a.Events.Count == 0 && a.Years.Count == 0
            && !candidate.HasFiles && !candidate.IsManager;
    }

    private static StaffMergeDecision Merge(RequestContext context, StaffMergeCandidate first, StaffMergeCandidate second, DateTimeOffset now)
    {
        // When both are empty the second goes.
        (StaffMergeCandidate kept, StaffMergeCandidate gone) = IsEmpty(second) ? (first, second) : (second, first);
        StaffRecord stays = kept.Aggregate.Record;
        StaffRecord goes = gone.Aggregate.Record;
        if (!IsEmpty(gone) || (stays.MemberId is not null && goes.MemberId is not null) || kept.Aggregate.LegalHold)
        {
            return new StaffMergeDecision(OpStatus.Conflict);
        }

        StaffRecord merged = stays with
        {
            MemberId = stays.MemberId ?? goes.MemberId,
            Email = stays.Email.Length == 0 ? goes.Email : stays.Email,
        };
        List<string> fields = [.. Changes(stays, merged).Select(static f => f.Name)];
        List<AuditLogEntry> audits =
        [
            Audit(
                context,
                AuditAction.StaffRecordDeleted,
                goes.Id,
                AuditDetail.StaffRecordDeleted(StaffRecordPolicy.ToWireDate(goes.LeavingDate), gone.Aggregate.RetentionMonths, []),
                now),
        ];
        if (fields.Count > 0)
        {
            audits.Add(Audit(context, AuditAction.StaffRecordChanged, stays.Id, AuditDetail.StaffFieldsChanged(fields), now));
        }

        return new StaffMergeDecision(OpStatus.Ok, merged, fields.Count > 0, goes.Id, audits);
    }

    private static bool TryNormalizeEmail(string email, out string normalized)
    {
        normalized = string.Empty;
        return string.IsNullOrWhiteSpace(email) || EmailAddressNormalizer.TryNormalize(email, out normalized);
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

    private StaffProtectionState Protection(RequestContext context, byte[]? keyCheck)
    {
        if (_protector is null)
        {
            return StaffProtectionState.NoKey;
        }

        if (keyCheck is null || _protector.CanOpenCheck(context.OrganizationId, keyCheck))
        {
            return StaffProtectionState.Available;
        }

        _logger.StaffRecordKeyMismatch(context.OrganizationId.Value);
        return StaffProtectionState.WrongKey;
    }

    private StaffWriteDecision Decide(RequestContext context, StaffRecordAggregate current, StaffWriteCommand command, DateTimeOffset now)
        => command switch
        {
            SaveStaffPersonalCommand c => this.DecideRecord(context, current, Personal(current.Record, c), null, now),
            SaveStaffPapersCommand c => this.DecidePapers(context, current, c, now),
            SaveStaffWorkCommand c => this.DecideRecord(context, current, Work(current.Record, c), null, now),
            SaveStaffPayInsuranceCommand c => this.DecidePayInsurance(context, current, c, now),
            SaveStaffLeavingCommand c => this.DecideRecord(context, current, Leaving(current.Record, c), null, now),
            SetStaffAccountCommand c => this.DecideRecord(context, current, current.Record with { MemberId = c.MemberId == Guid.Empty ? null : c.MemberId }, null, now),
            SaveStaffContractCommand c => this.DecideContract(context, current, c, now),
            SaveStaffPayCommand c => this.DecidePay(context, current, c, now),
            SaveStaffEventCommand c => DecideEvent(context, current, c, now),
            SaveStaffYearCommand c => DecideYear(context, current, c, now),
            DeleteStaffRowCommand c => DecideDeleteRow(context, current, c, now),
            _ => new StaffWriteDecision(OpStatus.Invalid),
        };

    // A section save: the audit names the fields that changed; nothing changed writes nothing.
    private StaffWriteDecision DecideRecord(
        RequestContext context,
        StaffRecordAggregate current,
        StaffRecord? changed,
        byte[]? keyCheck,
        DateTimeOffset now)
    {
        if (changed is null)
        {
            return new StaffWriteDecision(OpStatus.Invalid);
        }

        StaffRecord before = current.Record;
        List<FieldChange> fields = [.. Changes(before, changed)];
        if (fields.Count == 0)
        {
            return new StaffWriteDecision(OpStatus.Ok);
        }

        if (current.LegalHold && fields.Exists(static f => f.Emptied))
        {
            return new StaffWriteDecision(OpStatus.Conflict);
        }

        // A start date or a leaving date, once saved, ends "made by mistake" for good.
        if (changed.StartDate is not null || changed.LeavingDate is not null)
        {
            changed = changed with { RemovableAsMistake = false };
        }

        return new StaffWriteDecision(
            OpStatus.Ok,
            changed,
            Audit: Audit(context, AuditAction.StaffRecordChanged, before.Id, AuditDetail.StaffFieldsChanged([.. fields.Select(static f => f.Name)]), now),
            KeyCheck: keyCheck);
    }

    private StaffWriteDecision DecidePapers(RequestContext context, StaffRecordAggregate current, SaveStaffPapersCommand c, DateTimeOffset now)
    {
        if (!Enum.IsDefined(c.Kind)
            || !StaffRecordPolicy.TryReadDate(c.IssueDate, out DateOnly? issued)
            || !StaffRecordPolicy.TryReadDate(c.Expiry, out DateOnly? expiry)
            || !StaffRecordPolicy.TryNormalizeText(c.IssuePlace, StaffRecordPolicy.MaxText, multiline: false, out string place))
        {
            return new StaffWriteDecision(OpStatus.Invalid);
        }

        ProtectedEdit id = this.Edit(context, current, Guid.Empty, StaffProtectedField.IdNumber, c.IdNumberAction, c.IdNumber, current.Record.IdNumber);
        return id.Status != OpStatus.Ok
            ? new StaffWriteDecision(id.Status)
            : this.DecideRecord(
                context,
                current,
                current.Record with { PaperKind = c.Kind, IdNumber = id.Blob, IssueDate = issued, IssuePlace = place, PaperExpiry = expiry },
                id.KeyCheck,
                now);
    }

    private StaffWriteDecision DecidePayInsurance(RequestContext context, StaffRecordAggregate current, SaveStaffPayInsuranceCommand c, DateTimeOffset now)
    {
        // "Yes" comes with its first date; the other answers have none.
        if (!Enum.IsDefined(c.SocialInsurance)
            || !StaffRecordPolicy.TryReadDate(c.SocialInsuranceSince, out DateOnly? since)
            || c.SocialInsurance == StaffSocialInsurance.Yes != (since is not null)
            || !StaffRecordPolicy.TryNormalizeText(c.Bank, StaffRecordPolicy.MaxText, multiline: false, out string bank))
        {
            return new StaffWriteDecision(OpStatus.Invalid);
        }

        ProtectedEdit tax = this.Edit(context, current, Guid.Empty, StaffProtectedField.TaxCode, c.TaxCodeAction, c.TaxCode, current.Record.TaxCode);
        if (tax.Status != OpStatus.Ok)
        {
            return new StaffWriteDecision(tax.Status);
        }

        ProtectedEdit account = this.Edit(context, current, Guid.Empty, StaffProtectedField.AccountNumber, c.AccountNumberAction, c.AccountNumber, current.Record.AccountNumber);
        return account.Status != OpStatus.Ok
            ? new StaffWriteDecision(account.Status)
            : this.DecideRecord(
                context,
                current,
                current.Record with
                {
                    SocialInsurance = c.SocialInsurance,
                    SocialInsuranceSince = since,
                    TaxCode = tax.Blob,
                    Bank = bank,
                    AccountNumber = account.Blob,
                },
                tax.KeyCheck ?? account.KeyCheck,
                now);
    }

    private ProtectedEdit Edit(
        RequestContext context,
        StaffRecordAggregate current,
        Guid rowId,
        StaffProtectedField field,
        StaffValueAction action,
        string value,
        byte[]? stored)
    {
        switch (action)
        {
            case StaffValueAction.Keep:
                return new ProtectedEdit(OpStatus.Ok, stored, null);
            case StaffValueAction.Clear:
                return new ProtectedEdit(OpStatus.Ok, null, null);
            case StaffValueAction.Set:
                break;
            default:
                return new ProtectedEdit(OpStatus.Invalid, null, null);
        }

        if (!StaffRecordPolicy.TryNormalizeText(value, StaffRecordPolicy.MaxCode, multiline: false, out string normalized)
            || normalized.Length == 0)
        {
            return new ProtectedEdit(OpStatus.Invalid, null, null);
        }

        if (this.Protection(context, current.KeyCheck) != StaffProtectionState.Available)
        {
            return new ProtectedEdit(OpStatus.Unavailable, null, null);
        }

        byte[] blob = _protector!.Protect(context.OrganizationId, current.Record.Id, rowId, field, normalized);
        return new ProtectedEdit(OpStatus.Ok, blob, current.KeyCheck is null ? _protector.CreateCheck(context.OrganizationId) : null);
    }

    private StaffWriteDecision DecideContract(RequestContext context, StaffRecordAggregate current, SaveStaffContractCommand c, DateTimeOffset now)
    {
        bool annex = c.ContractRowId != Guid.Empty;
        if (c.RowId == Guid.Empty
            || !Enum.IsDefined(c.Type)
            || annex != (c.Type == StaffContractType.NotGiven)
            || !StaffRecordPolicy.TryNormalizeText(c.Number, StaffRecordPolicy.MaxCode, multiline: false, out string number)
            || !StaffRecordPolicy.TryReadDate(c.SigningDate, out DateOnly? signed)
            || signed is null
            || !StaffRecordPolicy.TryReadDate(c.Expiry, out DateOnly? expiry)
            || (annex && expiry is not null))
        {
            return new StaffWriteDecision(OpStatus.Invalid);
        }

        StaffContractRow? existing = current.Contracts.FirstOrDefault(r => r.Id == c.RowId);
        Guid? parent = annex ? c.ContractRowId : null;

        // A row stays what it is; an annex belongs to a contract of this record.
        if ((existing is not null && existing.ContractId != parent)
            || (annex && !current.Contracts.Any(r => r.Id == c.ContractRowId && r.ContractId is null)))
        {
            return new StaffWriteDecision(OpStatus.Invalid);
        }

        StaffContractRow row = new(c.RowId, parent, c.Type, number, signed.Value, expiry);
        bool emptied = existing is not null
            && ((existing.Number.Length > 0 && number.Length == 0) || (existing.Expiry is not null && expiry is null));
        return DecideRow(
            context,
            current,
            new StaffRowWrite(StaffRowKind.Contract, c.RowId, Contract: row),
            existing is not null,
            existing == row,
            emptied,
            current.Contracts.Count >= StaffRecordPolicy.MaxContracts,
            null,
            now);
    }

    private StaffWriteDecision DecidePay(RequestContext context, StaffRecordAggregate current, SaveStaffPayCommand c, DateTimeOffset now)
    {
        if (c.RowId == Guid.Empty
            || !StaffRecordPolicy.TryReadDate(c.EffectiveDate, out DateOnly? effective)
            || effective is null
            || !StaffRecordPolicy.TryNormalizeText(c.PayGrade, StaffRecordPolicy.MaxText, multiline: false, out string grade)
            || !Enum.IsDefined(c.SalaryAction)
            || (c.SalaryAction == StaffValueAction.Set && c.Salary is < 0 or > StaffRecordPolicy.MaxSalary))
        {
            return new StaffWriteDecision(OpStatus.Invalid);
        }

        StaffPayRowRecord? existing = current.Pay.FirstOrDefault(r => r.Id == c.RowId);
        ProtectedEdit salary = this.Edit(
            context,
            current,
            c.RowId,
            StaffProtectedField.Salary,
            c.SalaryAction,
            c.SalaryAction == StaffValueAction.Set ? StaffRecordPolicy.SalaryText(c.Salary) : string.Empty,
            existing?.Salary);
        if (salary.Status != OpStatus.Ok)
        {
            return new StaffWriteDecision(salary.Status);
        }

        if (salary.Blob is null && grade.Length == 0)
        {
            return new StaffWriteDecision(OpStatus.Invalid);
        }

        StaffPayRowRecord row = new(c.RowId, effective.Value, salary.Blob, grade);
        bool emptied = existing is not null
            && ((existing.Salary is not null && salary.Blob is null) || (existing.PayGrade.Length > 0 && grade.Length == 0));
        return DecideRow(
            context,
            current,
            new StaffRowWrite(StaffRowKind.Pay, c.RowId, Pay: row),
            existing is not null,
            existing == row,
            emptied,
            current.Pay.Count >= StaffRecordPolicy.MaxPayRows,
            salary.KeyCheck,
            now);
    }

    private static StaffWriteDecision DecideEvent(RequestContext context, StaffRecordAggregate current, SaveStaffEventCommand c, DateTimeOffset now)
    {
        if (c.RowId == Guid.Empty
            || c.Kind == StaffEventKind.NotGiven
            || !Enum.IsDefined(c.Kind)
            || !StaffRecordPolicy.TryReadDate(c.Date, out DateOnly? date)
            || date is null
            || !StaffRecordPolicy.TryNormalizeText(c.Text, StaffRecordPolicy.MaxLongText, multiline: true, out string text)
            || text.Length == 0)
        {
            return new StaffWriteDecision(OpStatus.Invalid);
        }

        StaffEventRow? existing = current.Events.FirstOrDefault(r => r.Id == c.RowId);
        StaffEventRow row = new(c.RowId, c.Kind, date.Value, text);
        return DecideRow(
            context,
            current,
            new StaffRowWrite(StaffRowKind.Event, c.RowId, Event: row),
            existing is not null,
            existing == row,
            emptied: false,
            current.Events.Count >= StaffRecordPolicy.MaxEvents,
            null,
            now);
    }

    private static StaffWriteDecision DecideYear(RequestContext context, StaffRecordAggregate current, SaveStaffYearCommand c, DateTimeOffset now)
    {
        if (c.RowId == Guid.Empty
            || c.Year is < StaffRecordPolicy.MinYear or > StaffRecordPolicy.MaxYear
            || c.DaysOffTenths is < 0 or > StaffRecordPolicy.MaxDaysOffTenths
            || c.OvertimeTenths is < 0 or > StaffRecordPolicy.MaxOvertimeTenths)
        {
            return new StaffWriteDecision(OpStatus.Invalid);
        }

        if (current.Years.Any(r => r.Year == c.Year && r.Id != c.RowId))
        {
            return new StaffWriteDecision(OpStatus.Conflict);
        }

        StaffYearRow? existing = current.Years.FirstOrDefault(r => r.Id == c.RowId);
        StaffYearRow row = new(c.RowId, c.Year, c.DaysOffTenths, c.OvertimeTenths);
        return DecideRow(
            context,
            current,
            new StaffRowWrite(StaffRowKind.Year, c.RowId, Year: row),
            existing is not null,
            existing == row,
            emptied: false,
            current.Years.Count >= StaffRecordPolicy.MaxYears,
            null,
            now);
    }

    private static StaffWriteDecision DecideDeleteRow(RequestContext context, StaffRecordAggregate current, DeleteStaffRowCommand c, DateTimeOffset now)
    {
        bool exists = c.Kind switch
        {
            StaffRowKind.Contract => current.Contracts.Any(r => r.Id == c.RowId),
            StaffRowKind.Pay => current.Pay.Any(r => r.Id == c.RowId),
            StaffRowKind.Event => current.Events.Any(r => r.Id == c.RowId),
            StaffRowKind.Year => current.Years.Any(r => r.Id == c.RowId),
            StaffRowKind.NotGiven or _ => false,
        };
        if (c.Kind == StaffRowKind.NotGiven || !Enum.IsDefined(c.Kind))
        {
            return new StaffWriteDecision(OpStatus.Invalid);
        }

        if (!exists)
        {
            return new StaffWriteDecision(OpStatus.NotFound);
        }

        return current.LegalHold
            ? new StaffWriteDecision(OpStatus.Conflict)
            : new StaffWriteDecision(
                OpStatus.Ok,
                current.Record,
                new StaffRowWrite(c.Kind, c.RowId, Delete: true),
                Audit(context, AuditAction.StaffRecordChanged, current.Record.Id, AuditDetail.StaffRowChanged(RowName(c.Kind), "deleted"), now));
    }

    private static StaffWriteDecision DecideRow(
        RequestContext context,
        StaffRecordAggregate current,
        StaffRowWrite row,
        bool exists,
        bool unchanged,
        bool emptied,
        bool full,
        byte[]? keyCheck,
        DateTimeOffset now)
    {
        if (unchanged)
        {
            return new StaffWriteDecision(OpStatus.Ok);
        }

        if ((current.LegalHold && emptied) || (!exists && full))
        {
            return new StaffWriteDecision(OpStatus.Conflict);
        }

        return new StaffWriteDecision(
            OpStatus.Ok,
            current.Record with { RemovableAsMistake = false },
            row,
            Audit(context, AuditAction.StaffRecordChanged, current.Record.Id, AuditDetail.StaffRowChanged(RowName(row.Kind), exists ? "corrected" : "added"), now),
            keyCheck);
    }

    private static string RowName(StaffRowKind kind)
        => kind switch
        {
            StaffRowKind.Contract => "contract",
            StaffRowKind.Pay => "pay",
            StaffRowKind.Event => "event",
            StaffRowKind.Year or StaffRowKind.NotGiven or _ => "year",
        };

    private static StaffRecord? Personal(StaffRecord record, SaveStaffPersonalCommand c)
    {
        if (!StaffRecordPolicy.TryNormalizeText(c.Name, StaffRecordPolicy.MaxName, multiline: false, out string name)
            || name.Length == 0
            || !Enum.IsDefined(c.Gender)
            || !StaffRecordPolicy.TryReadDate(c.BirthDate, out DateOnly? born)
            || !StaffRecordPolicy.TryNormalizeText(c.Nationality, StaffRecordPolicy.MaxText, multiline: false, out string nationality)
            || !StaffRecordPolicy.TryNormalizeText(c.Residence, StaffRecordPolicy.MaxText, multiline: false, out string residence)
            || !StaffRecordPolicy.TryNormalizeText(c.Phone, StaffRecordPolicy.MaxCode, multiline: false, out string phone)
            || !StaffRecordPolicy.TryNormalizeText(c.EmergencyName, StaffRecordPolicy.MaxName, multiline: false, out string emergencyName)
            || !StaffRecordPolicy.TryNormalizeText(c.EmergencyRelation, StaffRecordPolicy.MaxText, multiline: false, out string relation)
            || !StaffRecordPolicy.TryNormalizeText(c.EmergencyPhone, StaffRecordPolicy.MaxCode, multiline: false, out string emergencyPhone)
            || !TryNormalizeEmail(c.Email, out string email))
        {
            return null;
        }

        return record with
        {
            Name = name,
            Gender = c.Gender,
            BirthDate = born,
            Nationality = nationality,
            Residence = residence,
            Phone = phone,
            EmergencyName = emergencyName,
            EmergencyRelation = relation,
            EmergencyPhone = emergencyPhone,
            Email = email,
        };
    }

    private static StaffRecord? Work(StaffRecord record, SaveStaffWorkCommand c)
    {
        if (!StaffRecordPolicy.TryNormalizeText(c.EmployeeCode, StaffRecordPolicy.MaxCode, multiline: false, out string code)
            || !StaffRecordPolicy.TryNormalizeText(c.Position, StaffRecordPolicy.MaxText, multiline: false, out string position)
            || !StaffRecordPolicy.TryNormalizeText(c.Department, StaffRecordPolicy.MaxText, multiline: false, out string department)
            || !StaffRecordPolicy.TryReadDate(c.StartDate, out DateOnly? start)
            || !StaffRecordPolicy.TryNormalizeText(c.Qualification, StaffRecordPolicy.MaxText, multiline: false, out string qualification)
            || !StaffRecordPolicy.TryNormalizeText(c.SkillGrade, StaffRecordPolicy.MaxText, multiline: false, out string grade)
            || c.ManagerRecordId == record.Id)
        {
            return null;
        }

        return record with
        {
            EmployeeCode = code,
            Position = position,
            Department = department,
            StartDate = start,
            Qualification = qualification,
            SkillGrade = grade,
            ManagerRecordId = c.ManagerRecordId == Guid.Empty ? null : c.ManagerRecordId,
        };
    }

    private static StaffRecord? Leaving(StaffRecord record, SaveStaffLeavingCommand c)
        => StaffRecordPolicy.TryReadDate(c.Date, out DateOnly? date)
            && StaffRecordPolicy.TryNormalizeText(c.Reason, StaffRecordPolicy.MaxLongText, multiline: true, out string reason)
            && (date is not null || reason.Length == 0)
                ? record with { LeavingDate = date, LeavingReason = reason }
                : null;

    // Protected values compare by instance: keeping one hands the same array back, setting one always makes a new one.
    private static IEnumerable<FieldChange> Changes(StaffRecord a, StaffRecord b)
    {
        FieldChange?[] all =
        [
            Text("account", a.MemberId, b.MemberId),
            Text("name", a.Name, b.Name),
            Value("gender", a.Gender != b.Gender, b.Gender == MemberGender.Unspecified),
            Text("birthDate", a.BirthDate, b.BirthDate),
            Text("nationality", a.Nationality, b.Nationality),
            Text("residence", a.Residence, b.Residence),
            Text("phone", a.Phone, b.Phone),
            Text("emergencyName", a.EmergencyName, b.EmergencyName),
            Text("emergencyRelation", a.EmergencyRelation, b.EmergencyRelation),
            Text("emergencyPhone", a.EmergencyPhone, b.EmergencyPhone),
            Text("email", a.Email, b.Email),
            Value("paperKind", a.PaperKind != b.PaperKind, b.PaperKind == StaffPaperKind.NotGiven),
            Value("idNumber", !ReferenceEquals(a.IdNumber, b.IdNumber), b.IdNumber is null),
            Text("issueDate", a.IssueDate, b.IssueDate),
            Text("issuePlace", a.IssuePlace, b.IssuePlace),
            Text("paperExpiry", a.PaperExpiry, b.PaperExpiry),
            Text("employeeCode", a.EmployeeCode, b.EmployeeCode),
            Text("position", a.Position, b.Position),
            Text("department", a.Department, b.Department),
            Text("startDate", a.StartDate, b.StartDate),
            Text("qualification", a.Qualification, b.Qualification),
            Text("skillGrade", a.SkillGrade, b.SkillGrade),
            Text("manager", a.ManagerRecordId, b.ManagerRecordId),
            Value("socialInsurance", a.SocialInsurance != b.SocialInsurance, b.SocialInsurance == StaffSocialInsurance.NotAnswered),
            Text("socialInsuranceSince", a.SocialInsuranceSince, b.SocialInsuranceSince),
            Value("taxCode", !ReferenceEquals(a.TaxCode, b.TaxCode), b.TaxCode is null),
            Text("bank", a.Bank, b.Bank),
            Value("accountNumber", !ReferenceEquals(a.AccountNumber, b.AccountNumber), b.AccountNumber is null),
            Text("leavingDate", a.LeavingDate, b.LeavingDate),
            Text("leavingReason", a.LeavingReason, b.LeavingReason),
        ];
        return all.OfType<FieldChange>();
    }

    private static FieldChange? Value(string name, bool changed, bool empty)
        => changed ? new FieldChange(name, empty) : null;

    private static FieldChange? Text<T>(string name, T before, T after)
        => Value(name, !EqualityComparer<T>.Default.Equals(before, after), after is null or "");

    private readonly record struct ProtectedEdit(OpStatus Status, byte[]? Blob, byte[]? KeyCheck);

    private sealed record FieldChange(string Name, bool Emptied);
}
