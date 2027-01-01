// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Common;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;

namespace Nx.Domain.Identity.StaffRecords;

/// <summary>
/// A staff record as stored. The protected values are ciphertext; <see langword="null"/> is "not entered". Printing it
/// gives the id only.
/// </summary>
public sealed record StaffRecord
{
    /// <summary>Record id, made by the client.</summary>
    public required Guid Id { get; init; }

    /// <summary>Linked account, if any.</summary>
    public Guid? MemberId { get; init; }

    /// <summary>Name; the only field a record must have.</summary>
    public required string Name { get; init; }

    /// <summary>Gender.</summary>
    public MemberGender Gender { get; init; }

    /// <summary>Birth date.</summary>
    public DateOnly? BirthDate { get; init; }

    /// <summary>Nationality.</summary>
    public string Nationality { get; init; } = string.Empty;

    /// <summary>Residence.</summary>
    public string Residence { get; init; } = string.Empty;

    /// <summary>Phone number.</summary>
    public string Phone { get; init; } = string.Empty;

    /// <summary>Name of the emergency contact.</summary>
    public string EmergencyName { get; init; } = string.Empty;

    /// <summary>Relation of the emergency contact.</summary>
    public string EmergencyRelation { get; init; } = string.Empty;

    /// <summary>Phone number of the emergency contact.</summary>
    public string EmergencyPhone { get; init; } = string.Empty;

    /// <summary>Contact e-mail; it opens nothing and no sign-in reads it.</summary>
    public string Email { get; init; } = string.Empty;

    /// <summary>Kind of identity paper.</summary>
    public StaffPaperKind PaperKind { get; init; }

    /// <summary>Encrypted ID card or passport number.</summary>
    public byte[]? IdNumber { get; init; }

    /// <summary>Issue date of the paper.</summary>
    public DateOnly? IssueDate { get; init; }

    /// <summary>Issue place of the paper.</summary>
    public string IssuePlace { get; init; } = string.Empty;

    /// <summary>Expiry of the paper.</summary>
    public DateOnly? PaperExpiry { get; init; }

    /// <summary>Employee code, unique in the organization when given.</summary>
    public string EmployeeCode { get; init; } = string.Empty;

    /// <summary>Position.</summary>
    public string Position { get; init; } = string.Empty;

    /// <summary>Department.</summary>
    public string Department { get; init; } = string.Empty;

    /// <summary>Start date.</summary>
    public DateOnly? StartDate { get; init; }

    /// <summary>Qualification.</summary>
    public string Qualification { get; init; } = string.Empty;

    /// <summary>Skill grade.</summary>
    public string SkillGrade { get; init; } = string.Empty;

    /// <summary>Record of the direct manager, if any.</summary>
    public Guid? ManagerRecordId { get; init; }

    /// <summary>Answer on social insurance.</summary>
    public StaffSocialInsurance SocialInsurance { get; init; }

    /// <summary>First date of social insurance.</summary>
    public DateOnly? SocialInsuranceSince { get; init; }

    /// <summary>Encrypted tax code.</summary>
    public byte[]? TaxCode { get; init; }

    /// <summary>Bank.</summary>
    public string Bank { get; init; } = string.Empty;

    /// <summary>Encrypted account number.</summary>
    public byte[]? AccountNumber { get; init; }

    /// <summary>Leaving date.</summary>
    public DateOnly? LeavingDate { get; init; }

    /// <summary>Leaving reason.</summary>
    public string LeavingReason { get; init; } = string.Empty;

    /// <summary>
    /// Whether the record may still be deleted as made by mistake: a start date, a leaving date or a row, once saved, ends
    /// it for good.
    /// </summary>
    public bool RemovableAsMistake { get; init; } = true;

    /// <summary>Raised by every write of the record.</summary>
    public long Version { get; init; } = 1;

    /// <summary>The id only, never a value.</summary>
    public override string ToString() => $"{nameof(StaffRecord)} {this.Id}";
}

/// <summary>A contract, or an annex when <see cref="ContractId"/> names one.</summary>
public sealed record StaffContractRow(
    Guid Id,
    Guid? ContractId,
    StaffContractType Type,
    string Number,
    DateOnly SigningDate,
    DateOnly? Expiry);

/// <summary>A pay row; the salary is ciphertext.</summary>
public sealed record StaffPayRowRecord(Guid Id, DateOnly EffectiveDate, byte[]? Salary, string PayGrade);

/// <summary>An event; printing it gives the id only.</summary>
public sealed record StaffEventRow(Guid Id, StaffEventKind Kind, DateOnly Date, string Text)
{
    /// <summary>The id only, never the text.</summary>
    public override string ToString() => $"{nameof(StaffEventRow)} {this.Id}";
}

/// <summary>Days off and overtime hours of one year, in tenths.</summary>
public sealed record StaffYearRow(Guid Id, int Year, int DaysOffTenths, int OvertimeTenths);

/// <summary>A record with its rows and what decisions about it need.</summary>
public sealed record StaffRecordAggregate
{
    /// <summary>The record.</summary>
    public required StaffRecord Record { get; init; }

    /// <summary>Required fields the record lacks; filled where one record is read to be shown.</summary>
    public StaffMissingFields Missing { get; init; }

    /// <summary>Contracts and annexes.</summary>
    public IReadOnlyList<StaffContractRow> Contracts { get; init; } = [];

    /// <summary>Pay rows.</summary>
    public IReadOnlyList<StaffPayRowRecord> Pay { get; init; } = [];

    /// <summary>Events.</summary>
    public IReadOnlyList<StaffEventRow> Events { get; init; } = [];

    /// <summary>Figures by year.</summary>
    public IReadOnlyList<StaffYearRow> Years { get; init; } = [];

    /// <summary>Name of the linked account.</summary>
    public string AccountName { get; init; } = string.Empty;

    /// <summary>Name of the direct manager.</summary>
    public string ManagerName { get; init; } = string.Empty;

    /// <summary>Whether the organization is under legal hold.</summary>
    public bool LegalHold { get; init; }

    /// <summary>Retention term in months after leaving; <c>0</c> is not set.</summary>
    public int RetentionMonths { get; init; }

    /// <summary>The organization's encrypted check value, once a protected value was stored.</summary>
    public byte[]? KeyCheck { get; init; }
}

/// <summary>One row to add, correct or delete.</summary>
public sealed record StaffRowWrite(
    StaffRowKind Kind,
    Guid RowId,
    bool Delete = false,
    StaffContractRow? Contract = null,
    StaffPayRowRecord? Pay = null,
    StaffEventRow? Event = null,
    StaffYearRow? Year = null);

/// <summary>
/// What a write of one record does, decided inside the transaction that holds it. A status other than
/// <see cref="OpStatus.Ok"/>, or no <see cref="Record"/>, writes nothing.
/// </summary>
public sealed record StaffWriteDecision(
    OpStatus Status,
    StaffRecord? Record = null,
    StaffRowWrite? Row = null,
    AuditLogEntry? Audit = null,
    byte[]? KeyCheck = null);

/// <summary>A decision that only records something, or refuses.</summary>
public sealed record StaffAuditDecision(OpStatus Status, AuditLogEntry? Audit = null);

/// <summary>
/// Which people to list, with what the caller may see already decided. <see cref="RecordId"/> or
/// <see cref="AccountMemberId"/> names one person and comes with no other filter.
/// </summary>
public sealed record PeopleFilter(
    string Search,
    StaffEmploymentFilter Employment,
    bool MissingOnly,
    int ContractExpiringDays,
    bool RetentionOverOnly,
    PeopleSignInFilter SignIn,
    Guid RecordId,
    Guid AccountMemberId,
    PeopleCursor? After,
    bool AccountsWithoutRecord,
    bool ActiveAccountsOnly,
    bool WithEmail,
    bool WithAccounts,
    DateOnly Today,
    DateTimeOffset Now,
    int PageSize)
{
    /// <summary>
    /// Accounts only, those with a record included, and nothing of any record: the caller may not read staff records.
    /// </summary>
    public bool AccountsOnly { get; init; }

    /// <summary>Only this department, apart from case and outer spaces; empty for all. Never logged.</summary>
    public string Department { get; init; } = string.Empty;

    /// <summary>Only accounts that hold this role now; empty for all.</summary>
    public Guid RoleId { get; init; }

    /// <summary>Only these accounts; empty for all.</summary>
    public IReadOnlyList<Guid> AccountIds { get; init; } = [];

    /// <summary>Whether a page is asked by number: then <see cref="Offset"/>, <see cref="Sort"/> and the total count.</summary>
    public bool Numbered { get; init; }

    /// <summary>Rows before a numbered page.</summary>
    public int Offset { get; init; }

    /// <summary>The order of a numbered page; empty values last, ties by name, id and record before account.</summary>
    public PeopleSort Sort { get; init; }

    /// <summary>Largest first.</summary>
    public bool Descending { get; init; }

    /// <summary>How far the matching people of a numbered page are counted.</summary>
    public int CountCap { get; init; } = PageTotal.Cap;

    /// <summary>Never prints the search text, the department or a cursor name.</summary>
    public override string ToString() => $"{nameof(PeopleFilter)} {this.SignIn}";
}

/// <summary>Where a page ended: the name and the one id of its last row.</summary>
public sealed record PeopleCursor(string SortName, Guid RecordId, Guid AccountMemberId)
{
    /// <summary>The ids only.</summary>
    public override string ToString() => $"{nameof(PeopleCursor)} {this.RecordId} {this.AccountMemberId}";
}

/// <summary>One person: a record, its account, or both. An empty id is none; printing it gives the ids only.</summary>
public sealed record PeopleRow(
    Guid RecordId,
    Guid AccountMemberId,
    string Name,
    string SortName,
    string AccountName,
    string AccountEmail,
    string ContactEmail,
    string EmployeeCode,
    string Position,
    string Department,
    DateOnly? LeavingDate,
    DateOnly? ContractExpiry,
    StaffMissingFields Missing,
    Guid AccountAvatarObjectId = default)
{
    /// <summary>Day work began.</summary>
    public DateOnly? StartDate { get; init; }

    /// <summary>The ids only, never a value.</summary>
    public override string ToString() => $"{nameof(PeopleRow)} {this.RecordId} {this.AccountMemberId}";
}

/// <summary>A page of people, the accounts on it where they were asked for, and the organization's check value.</summary>
public sealed record PeoplePage(IReadOnlyList<PeopleRow> Rows, IReadOnlyList<AdminMemberRow> Accounts, bool HasMore, byte[]? KeyCheck)
{
    /// <summary>How many people match, on a numbered page.</summary>
    public PageTotal Total { get; init; }

    /// <summary>The departments of the records, the most used first, on a numbered page of a reader of records.</summary>
    public IReadOnlyList<string> Departments { get; init; } = [];
}

/// <summary>Two records that may be one person, as the transaction that holds them read them.</summary>
public sealed record StaffMergeCandidate(StaffRecordAggregate Aggregate, bool HasFiles, bool IsManager);

/// <summary>
/// What a merge does: a status other than <see cref="OpStatus.Ok"/> writes nothing; else <see cref="Removed"/> goes and
/// <see cref="Kept"/> is written when <see cref="KeptChanged"/> is set.
/// </summary>
public sealed record StaffMergeDecision(
    OpStatus Status,
    StaffRecord? Kept = null,
    bool KeptChanged = false,
    Guid Removed = default,
    IReadOnlyList<AuditLogEntry>? Audits = null);

/// <summary>The figures of one kind of reminder.</summary>
public sealed record StaffReminderCount(StaffReminderKind Kind, int Due, int Over, int Hidden);

/// <summary>What is due, counted, and why no retention term is told.</summary>
public sealed record StaffReminderCounts(IReadOnlyList<StaffReminderCount> Kinds, StaffReminderSilence Silence);

/// <summary>Which reminders to read; <see cref="After"/> is the last one of the page before.</summary>
public sealed record StaffReminderFilter(
    StaffReminderKind Kind,
    bool HiddenOnly,
    (DateOnly Due, Guid RecordId, StaffReminderKind Kind)? After,
    DateOnly Today,
    int PageSize);

/// <summary>One reminder. <see cref="HiddenUntil"/> is set while it is hidden.</summary>
public sealed record StaffReminderRow(
    Guid RecordId,
    string Name,
    string EmployeeCode,
    StaffReminderKind Kind,
    bool Probation,
    DateOnly Due,
    DateOnly? HiddenUntil);

/// <summary>One page of reminders.</summary>
public sealed record StaffReminderPage(IReadOnlyList<StaffReminderRow> Rows, bool HasMore);

/// <summary>
/// What a change of one reminder does: a status other than <see cref="OpStatus.Ok"/> writes nothing, and neither does
/// <see cref="OpStatus.Ok"/> without an audit row. <see cref="ReturnOn"/> is null to show the reminder again.
/// </summary>
public sealed record StaffReminderDecision(OpStatus Status, DateOnly? ReturnOn = null, AuditLogEntry? Audit = null);
