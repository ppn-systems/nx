// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Abstractions.Identity.People;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.People.C2S;
using Nx.Contracts.Identity.People.S2C;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Contracts.Identity.StaffRecords.C2S;
using Nx.Contracts.Identity.StaffRecords.S2C;
using Nx.Domain.Identity.People;
using Nx.Domain.Identity.StaffRecords;

namespace Nx.Handlers.Internal;

/// <summary>Fills the staff record replies. Every field is set on every path; replies come from a pool.</summary>
internal static class StaffRecordWireMapper
{
    public static void Fill(ListPeopleReply reply, PeopleOutcome outcome)
    {
        reply.Status = outcome.Status;
        reply.Protection = outcome.Protection;
        reply.People =
        [
            .. outcome.Rows.Select(static row => new PersonRowWire
            {
                RecordId = row.RecordId,
                AccountMemberId = row.AccountMemberId,
                Name = row.Name,
                AccountName = row.AccountName,
                AccountEmail = row.AccountEmail,
                ContactEmail = row.ContactEmail,
                EmployeeCode = row.EmployeeCode,
                Position = row.Position,
                Department = row.Department,
                LeavingDate = StaffRecordPolicy.ToWireDate(row.LeavingDate),
                ContractExpiry = StaffRecordPolicy.ToWireDate(row.ContractExpiry),
                Missing = row.Missing,
                AccountAvatarObjectId = row.AccountAvatarObjectId,
                StartDate = StaffRecordPolicy.ToWireDate(row.StartDate),
            }),
        ];
        reply.Accounts = IdentityWireMapper.ToWireAdminMembers(outcome.Accounts);
        reply.HasMore = outcome.HasMore;
        reply.Total = outcome.Total.Total;
        reply.TotalIsMore = outcome.Total.IsMore;
        reply.Departments = [.. outcome.Departments];

        // A numbered page is not continued by a cursor: its order need not be the cursor's.
        PeopleRow? last = outcome.HasMore && outcome.Total == default && outcome.Rows.Count > 0 ? outcome.Rows[^1] : null;
        reply.NextName = last?.SortName ?? string.Empty;

        // The record's id where there is one, else the account's: what orders the row.
        reply.NextRecordId = last?.RecordId ?? Guid.Empty;
        reply.NextAccountId = last is { RecordId: var record, AccountMemberId: var account } && record == Guid.Empty ? account : Guid.Empty;
    }

    public static PeopleQuery ToQuery(ListPeople p)
        => new(p.Search, p.Employment, p.MissingOnly, p.ContractExpiringDays, p.RetentionOverOnly, p.SignIn, p.RecordId, p.AccountMemberId, p.AfterName, p.AfterRecordId, p.AfterAccountId)
        {
            Page = p.Page,
            Limit = p.Limit,
            Sort = p.Sort,
            Descending = p.Descending,
            Department = p.Department,
            RoleId = p.RoleId,
            AccountIds = [.. p.AccountIds],
        };

    public static void Fill(GetStaffRecordReply reply, StaffRecordOutcome outcome)
    {
        StaffRecordAggregate? aggregate = outcome.Aggregate;
        StaffRecord? record = aggregate?.Record;
        reply.Status = outcome.Status;
        reply.Protection = outcome.Protection;
        reply.RecordId = record?.Id ?? Guid.Empty;
        reply.Version = record?.Version ?? 0;
        reply.AccountMemberId = record?.MemberId ?? Guid.Empty;
        reply.AccountName = aggregate?.AccountName ?? string.Empty;
        reply.RemovableAsMistake = record?.RemovableAsMistake ?? false;
        reply.RetentionOver = outcome.RetentionOver;
        reply.Missing = aggregate?.Missing ?? StaffMissingFields.None;
        reply.Personal = record is null ? new StaffPersonalWire() : new StaffPersonalWire
        {
            Name = record.Name,
            Gender = record.Gender,
            BirthDate = StaffRecordPolicy.ToWireDate(record.BirthDate),
            Nationality = record.Nationality,
            Residence = record.Residence,
            Phone = record.Phone,
            EmergencyName = record.EmergencyName,
            EmergencyRelation = record.EmergencyRelation,
            EmergencyPhone = record.EmergencyPhone,
            Email = record.Email,
        };
        reply.Papers = record is null ? new StaffPapersWire() : new StaffPapersWire
        {
            Kind = record.PaperKind,
            HasIdNumber = record.IdNumber is not null,
            IssueDate = StaffRecordPolicy.ToWireDate(record.IssueDate),
            IssuePlace = record.IssuePlace,
            Expiry = StaffRecordPolicy.ToWireDate(record.PaperExpiry),
        };
        reply.Work = record is null ? new StaffWorkWire() : new StaffWorkWire
        {
            EmployeeCode = record.EmployeeCode,
            Position = record.Position,
            Department = record.Department,
            StartDate = StaffRecordPolicy.ToWireDate(record.StartDate),
            Qualification = record.Qualification,
            SkillGrade = record.SkillGrade,
            ManagerRecordId = record.ManagerRecordId ?? Guid.Empty,
            ManagerName = aggregate!.ManagerName,
        };
        reply.PayInsurance = record is null ? new StaffPayInsuranceWire() : new StaffPayInsuranceWire
        {
            SocialInsurance = record.SocialInsurance,
            SocialInsuranceSince = StaffRecordPolicy.ToWireDate(record.SocialInsuranceSince),
            HasTaxCode = record.TaxCode is not null,
            Bank = record.Bank,
            HasAccountNumber = record.AccountNumber is not null,
        };
        reply.Leaving = record is null ? new StaffLeavingWire() : new StaffLeavingWire
        {
            Date = StaffRecordPolicy.ToWireDate(record.LeavingDate),
            Reason = record.LeavingReason,
        };
        reply.Contracts = aggregate is null ? [] :
        [
            .. aggregate.Contracts.Select(static row => new StaffContractWire
            {
                RowId = row.Id,
                ContractRowId = row.ContractId ?? Guid.Empty,
                Type = row.Type,
                Number = row.Number,
                SigningDate = StaffRecordPolicy.ToWireDate(row.SigningDate),
                Expiry = StaffRecordPolicy.ToWireDate(row.Expiry),
            }),
        ];
        reply.Pay = aggregate is null ? [] :
        [
            .. aggregate.Pay.Select(static row => new StaffPayWire
            {
                RowId = row.Id,
                EffectiveDate = StaffRecordPolicy.ToWireDate(row.EffectiveDate),
                HasSalary = row.Salary is not null,
                PayGrade = row.PayGrade,
            }),
        ];
        reply.Events = aggregate is null ? [] :
        [
            .. aggregate.Events.Select(static row => new StaffEventWire
            {
                RowId = row.Id,
                Kind = row.Kind,
                Date = StaffRecordPolicy.ToWireDate(row.Date),
                Text = row.Text,
            }),
        ];
        reply.Years = aggregate is null ? [] :
        [
            .. aggregate.Years.Select(static row => new StaffYearWire
            {
                RowId = row.Id,
                Year = row.Year,
                DaysOffTenths = row.DaysOffTenths,
                OvertimeTenths = row.OvertimeTenths,
            }),
        ];
    }

    public static void Fill(CountStaffRemindersReply reply, OpStatus status, DateOnly today, StaffReminderCounts? counts)
    {
        reply.Status = status;
        reply.Today = counts is null ? 0 : StaffRecordPolicy.ToWireDate(today);
        reply.Silence = counts?.Silence ?? StaffReminderSilence.None;
        reply.Counts = counts is null ? [] :
        [
            .. counts.Kinds.Select(static count => new StaffReminderCountWire
            {
                Kind = count.Kind,
                Due = count.Due,
                Over = count.Over,
                Hidden = count.Hidden,
            }),
        ];
    }

    public static StaffReminderQuery ToQuery(ListStaffReminders p)
        => new(p.Kind, p.HiddenOnly, p.AfterDueDate, p.AfterRecordId, p.AfterKind);

    public static void Fill(ListStaffRemindersReply reply, StaffReminderListOutcome outcome)
    {
        reply.Status = outcome.Status;
        reply.Today = outcome.Status == OpStatus.Ok ? StaffRecordPolicy.ToWireDate(outcome.Today) : 0;
        reply.Rows =
        [
            .. outcome.Rows.Select(static item => new StaffReminderRowWire
            {
                RecordId = item.Row.RecordId,
                Name = item.Row.Name,
                EmployeeCode = item.Row.EmployeeCode,
                Kind = item.Row.Kind,
                Probation = item.Row.Probation,
                DueDate = StaffRecordPolicy.ToWireDate(item.Row.Due),
                HiddenUntil = StaffRecordPolicy.ToWireDate(item.Row.HiddenUntil),
                ReturnsOn = StaffRecordPolicy.ToWireDate(item.ReturnsOn),
            }),
        ];
        reply.HasMore = outcome.HasMore;
    }

    public static void Fill(RevealStaffValueReply reply, StaffRevealOutcome outcome)
    {
        reply.Status = outcome.Status;
        reply.Value = outcome.Value;
        reply.Salaries =
        [
            .. outcome.Salaries.Select(static salary => new StaffSalaryWire
            {
                RowId = salary.RowId,
                Amount = salary.Amount,
                Readable = salary.Readable,
            }),
        ];
    }

    public static SaveStaffPersonalCommand ToCommand(SaveStaffPersonal p)
        => new(p.Name, p.Gender, p.BirthDate, p.Nationality, p.Residence, p.Phone, p.EmergencyName, p.EmergencyRelation, p.EmergencyPhone, p.Email);

    public static SaveStaffPapersCommand ToCommand(SaveStaffPapers p)
        => new(p.Kind, p.IdNumberAction, p.IdNumber, p.IssueDate, p.IssuePlace, p.Expiry);

    public static SaveStaffWorkCommand ToCommand(SaveStaffWork p)
        => new(p.EmployeeCode, p.Position, p.Department, p.StartDate, p.Qualification, p.SkillGrade, p.ManagerRecordId);

    public static SaveStaffPayInsuranceCommand ToCommand(SaveStaffPayInsurance p)
        => new(p.SocialInsurance, p.SocialInsuranceSince, p.TaxCodeAction, p.TaxCode, p.Bank, p.AccountNumberAction, p.AccountNumber);

    public static SaveStaffLeavingCommand ToCommand(SaveStaffLeaving p)
        => new(p.Date, p.Reason);

    public static SetStaffAccountCommand ToCommand(SetStaffRecordAccount p)
        => new(p.MemberId);

    public static SaveStaffContractCommand ToCommand(SaveStaffContract p)
        => new(p.RowId, p.ContractRowId, p.Type, p.Number, p.SigningDate, p.Expiry);

    public static SaveStaffPayCommand ToCommand(SaveStaffPay p)
        => new(p.RowId, p.EffectiveDate, p.SalaryAction, p.Salary, p.PayGrade);

    public static SaveStaffEventCommand ToCommand(SaveStaffEventEntry p)
        => new(p.RowId, p.Kind, p.Date, p.Text);

    public static SaveStaffYearCommand ToCommand(SaveStaffYear p)
        => new(p.RowId, p.Year, p.DaysOffTenths, p.OvertimeTenths);

    public static DeleteStaffRowCommand ToCommand(DeleteStaffRow p)
        => new(p.Kind, p.RowId);
}
