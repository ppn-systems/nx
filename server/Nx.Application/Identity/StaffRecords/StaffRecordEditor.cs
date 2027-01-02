// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.StaffRecords;

namespace Nx.Application.Identity.StaffRecords;

/// <summary>What one write does to a record. No store: the record as the transaction holds it goes in, the decision comes out.</summary>
internal sealed class StaffRecordEditor
{
    private readonly IStaffValueProtector? _protector;
    private readonly ILogger _logger;

    public StaffRecordEditor(IStaffValueProtector? protector, ILogger logger)
    {
        _protector = protector;
        _logger = logger;
    }

    public StaffWriteDecision Decide(RequestContext context, StaffRecordAggregate current, StaffWriteCommand command, DateTimeOffset now)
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
            Audit: StaffRecordAudit.Entry(context, AuditAction.StaffRecordChanged, before.Id, StaffRecordAuditDetail.StaffFieldsChanged([.. fields.Select(static f => f.Field)]), now),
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

        if (StaffRecordProtection.StateOf(_protector, _logger, context, current.KeyCheck) != StaffProtectionState.Available)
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
                StaffRecordAudit.Entry(context, AuditAction.StaffRecordChanged, current.Record.Id, StaffRecordAuditDetail.StaffRowChanged(RowName(c.Kind), "deleted"), now));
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
            StaffRecordAudit.Entry(context, AuditAction.StaffRecordChanged, current.Record.Id, StaffRecordAuditDetail.StaffRowChanged(RowName(row.Kind), exists ? "corrected" : "added"), now),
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
    internal static IEnumerable<FieldChange> Changes(StaffRecord a, StaffRecord b)
    {
        FieldChange?[] all =
        [
            Text(AuditFieldName.StaffAccount, a.MemberId, b.MemberId),
            Text(AuditFieldName.StaffName, a.Name, b.Name),
            Value(AuditFieldName.StaffGender, a.Gender != b.Gender, b.Gender == MemberGender.Unspecified),
            Text(AuditFieldName.StaffBirthDate, a.BirthDate, b.BirthDate),
            Text(AuditFieldName.StaffNationality, a.Nationality, b.Nationality),
            Text(AuditFieldName.StaffResidence, a.Residence, b.Residence),
            Text(AuditFieldName.StaffPhone, a.Phone, b.Phone),
            Text(AuditFieldName.StaffEmergencyName, a.EmergencyName, b.EmergencyName),
            Text(AuditFieldName.StaffEmergencyRelation, a.EmergencyRelation, b.EmergencyRelation),
            Text(AuditFieldName.StaffEmergencyPhone, a.EmergencyPhone, b.EmergencyPhone),
            Text(AuditFieldName.StaffEmail, a.Email, b.Email),
            Value(AuditFieldName.StaffPaperKind, a.PaperKind != b.PaperKind, b.PaperKind == StaffPaperKind.NotGiven),
            Value(AuditFieldName.StaffIdNumber, !ReferenceEquals(a.IdNumber, b.IdNumber), b.IdNumber is null),
            Text(AuditFieldName.StaffIssueDate, a.IssueDate, b.IssueDate),
            Text(AuditFieldName.StaffIssuePlace, a.IssuePlace, b.IssuePlace),
            Text(AuditFieldName.StaffPaperExpiry, a.PaperExpiry, b.PaperExpiry),
            Text(AuditFieldName.StaffEmployeeCode, a.EmployeeCode, b.EmployeeCode),
            Text(AuditFieldName.StaffPosition, a.Position, b.Position),
            Text(AuditFieldName.StaffDepartment, a.Department, b.Department),
            Text(AuditFieldName.StaffStartDate, a.StartDate, b.StartDate),
            Text(AuditFieldName.StaffQualification, a.Qualification, b.Qualification),
            Text(AuditFieldName.StaffSkillGrade, a.SkillGrade, b.SkillGrade),
            Text(AuditFieldName.StaffManager, a.ManagerRecordId, b.ManagerRecordId),
            Value(AuditFieldName.StaffSocialInsurance, a.SocialInsurance != b.SocialInsurance, b.SocialInsurance == StaffSocialInsurance.NotAnswered),
            Text(AuditFieldName.StaffSocialInsuranceSince, a.SocialInsuranceSince, b.SocialInsuranceSince),
            Value(AuditFieldName.StaffTaxCode, !ReferenceEquals(a.TaxCode, b.TaxCode), b.TaxCode is null),
            Text(AuditFieldName.StaffBank, a.Bank, b.Bank),
            Value(AuditFieldName.StaffAccountNumber, !ReferenceEquals(a.AccountNumber, b.AccountNumber), b.AccountNumber is null),
            Text(AuditFieldName.StaffLeavingDate, a.LeavingDate, b.LeavingDate),
            Text(AuditFieldName.StaffLeavingReason, a.LeavingReason, b.LeavingReason),
        ];
        return all.OfType<FieldChange>();
    }

    private static FieldChange? Value(AuditFieldName field, bool changed, bool empty)
        => changed ? new FieldChange(field, empty) : null;

    private static FieldChange? Text<T>(AuditFieldName field, T before, T after)
        => Value(field, !EqualityComparer<T>.Default.Equals(before, after), after is null or "");

    internal static bool TryNormalizeEmail(string email, out string normalized)
    {
        normalized = string.Empty;
        return string.IsNullOrWhiteSpace(email) || EmailAddressNormalizer.TryNormalize(email, out normalized);
    }

    private readonly record struct ProtectedEdit(OpStatus Status, byte[]? Blob, byte[]? KeyCheck);

    internal sealed record FieldChange(AuditFieldName Field, bool Emptied);
}
