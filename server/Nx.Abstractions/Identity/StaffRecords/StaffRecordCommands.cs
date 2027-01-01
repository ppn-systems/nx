// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Common;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.StaffRecords;

namespace Nx.Abstractions.Identity.StaffRecords;

/// <summary>One write of a staff record. Dates are <c>yyyymmdd</c>; printing a command gives its name only.</summary>
public abstract record StaffWriteCommand
{
    /// <summary>The name of the command only, never a value.</summary>
    public sealed override string ToString() => this.GetType().Name;
}

/// <summary>Saves the personal section.</summary>
public sealed record SaveStaffPersonalCommand(
    string Name,
    MemberGender Gender,
    int BirthDate,
    string Nationality,
    string Residence,
    string Phone,
    string EmergencyName,
    string EmergencyRelation,
    string EmergencyPhone,
    string Email) : StaffWriteCommand;

/// <summary>Saves the papers section.</summary>
public sealed record SaveStaffPapersCommand(
    StaffPaperKind Kind,
    StaffValueAction IdNumberAction,
    string IdNumber,
    int IssueDate,
    string IssuePlace,
    int Expiry) : StaffWriteCommand;

/// <summary>Saves the work section.</summary>
public sealed record SaveStaffWorkCommand(
    string EmployeeCode,
    string Position,
    string Department,
    int StartDate,
    string Qualification,
    string SkillGrade,
    Guid ManagerRecordId) : StaffWriteCommand;

/// <summary>Saves the pay and insurance section.</summary>
public sealed record SaveStaffPayInsuranceCommand(
    StaffSocialInsurance SocialInsurance,
    int SocialInsuranceSince,
    StaffValueAction TaxCodeAction,
    string TaxCode,
    string Bank,
    StaffValueAction AccountNumberAction,
    string AccountNumber) : StaffWriteCommand;

/// <summary>Saves or clears the leaving date and reason.</summary>
public sealed record SaveStaffLeavingCommand(int Date, string Reason) : StaffWriteCommand;

/// <summary>Links or, with an empty id, unlinks an account.</summary>
public sealed record SetStaffAccountCommand(Guid MemberId) : StaffWriteCommand;

/// <summary>Adds or corrects a contract or an annex.</summary>
public sealed record SaveStaffContractCommand(
    Guid RowId,
    Guid ContractRowId,
    StaffContractType Type,
    string Number,
    int SigningDate,
    int Expiry) : StaffWriteCommand;

/// <summary>Adds or corrects a pay row.</summary>
public sealed record SaveStaffPayCommand(
    Guid RowId,
    int EffectiveDate,
    StaffValueAction SalaryAction,
    long Salary,
    string PayGrade) : StaffWriteCommand;

/// <summary>Adds or corrects an event.</summary>
public sealed record SaveStaffEventCommand(Guid RowId, StaffEventKind Kind, int Date, string Text) : StaffWriteCommand;

/// <summary>Adds or corrects the figures of a year.</summary>
public sealed record SaveStaffYearCommand(Guid RowId, int Year, int DaysOffTenths, int OvertimeTenths) : StaffWriteCommand;

/// <summary>Deletes one row.</summary>
public sealed record DeleteStaffRowCommand(StaffRowKind Kind, Guid RowId) : StaffWriteCommand;

/// <summary>One record; <see cref="Aggregate"/> is null unless <see cref="Status"/> is <see cref="OpStatus.Ok"/>.</summary>
public sealed record StaffRecordOutcome(
    OpStatus Status,
    StaffProtectionState Protection,
    StaffRecordAggregate? Aggregate,
    bool RetentionOver)
{
    /// <summary>A refusal.</summary>
    public static StaffRecordOutcome Refused(OpStatus status) => new(status, StaffProtectionState.Unknown, null, false);
}

/// <summary>One opened salary.</summary>
public sealed record StaffOpenedSalary(Guid RowId, long Amount, bool Readable)
{
    /// <summary>Never prints the salary.</summary>
    public override string ToString() => $"{nameof(StaffOpenedSalary)} {this.RowId}";
}

/// <summary>The answer to opening a protected value; printing it gives the status only.</summary>
public sealed record StaffRevealOutcome(OpStatus Status, string Value, IReadOnlyList<StaffOpenedSalary> Salaries)
{
    /// <summary>A refusal.</summary>
    public static StaffRevealOutcome Refused(OpStatus status) => new(status, string.Empty, []);

    /// <summary>Never prints a value.</summary>
    public override string ToString() => $"{nameof(StaffRevealOutcome)} {this.Status}";
}

/// <summary>Which people to list; with a record or an account, that one person and no other filter.</summary>
public sealed record PeopleQuery(
    string Search,
    StaffEmploymentFilter Employment,
    bool MissingOnly,
    int ContractExpiringDays,
    bool RetentionOverOnly,
    PeopleSignInFilter SignIn,
    Guid RecordId,
    Guid AccountMemberId,
    string AfterName,
    Guid AfterRecordId,
    Guid AfterAccountId)
{
    /// <summary>Most accounts named in one request.</summary>
    public const int MaxAccountIds = 100;

    /// <summary>The page by number, from 1; 0 reads by cursor.</summary>
    public int Page { get; init; }

    /// <summary>Most rows of a page; 0 for the usual 50.</summary>
    public int Limit { get; init; }

    /// <summary>The order of numbered pages.</summary>
    public PeopleSort Sort { get; init; }

    /// <summary>Largest first.</summary>
    public bool Descending { get; init; }

    /// <summary>Only this department; empty for all. Never logged.</summary>
    public string Department { get; init; } = string.Empty;

    /// <summary>Only accounts that hold this role; empty for all.</summary>
    public Guid RoleId { get; init; }

    /// <summary>These accounts and nothing else; empty for the list.</summary>
    public IReadOnlyList<Guid> AccountIds { get; init; } = [];

    /// <summary>Never prints the search text, the department or the cursor name.</summary>
    public override string ToString() => $"{nameof(PeopleQuery)} {this.SignIn}";
}

/// <summary>A page of people.</summary>
public sealed record PeopleOutcome(
    OpStatus Status,
    StaffProtectionState Protection,
    IReadOnlyList<PeopleRow> Rows,
    IReadOnlyList<AdminMemberRow> Accounts,
    bool HasMore)
{
    /// <summary>How many people match, on a numbered page.</summary>
    public PageTotal Total { get; init; }

    /// <summary>The departments of the records, on a numbered page.</summary>
    public IReadOnlyList<string> Departments { get; init; } = [];

    /// <summary>A refusal.</summary>
    public static PeopleOutcome Refused(OpStatus status) => new(status, StaffProtectionState.Unknown, [], [], false);
}

/// <summary>Which reminders to list, as asked; the cursor is empty for the first page.</summary>
public sealed record StaffReminderQuery(
    StaffReminderKind Kind,
    bool HiddenOnly,
    int AfterDueDate,
    Guid AfterRecordId,
    StaffReminderKind AfterKind);

/// <summary>One reminder and the day it would come back if the caller hid it now, null when they cannot.</summary>
public sealed record StaffReminderItem(StaffReminderRow Row, DateOnly? ReturnsOn);

/// <summary>A page of reminders.</summary>
public sealed record StaffReminderListOutcome(OpStatus Status, DateOnly Today, IReadOnlyList<StaffReminderItem> Rows, bool HasMore)
{
    /// <summary>Nothing but why.</summary>
    public static StaffReminderListOutcome Refused(OpStatus status) => new(status, default, [], false);
}
