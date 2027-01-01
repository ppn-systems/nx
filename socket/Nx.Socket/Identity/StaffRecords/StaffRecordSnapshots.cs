// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.Members;

namespace Nx.Socket.Identity.StaffRecords;

// Dates are an int yyyymmdd; 0 is none.

/// <summary>Personal section; read and saved as it is.</summary>
public sealed record StaffPersonal(
    string Name,
    MemberGender Gender = MemberGender.Unspecified,
    int BirthDate = 0,
    string Nationality = "",
    string Residence = "",
    string Phone = "",
    string EmergencyName = "",
    string EmergencyRelation = "",
    string EmergencyPhone = "",
    string Email = "");

/// <summary>What a save does with a protected text value.</summary>
public sealed record StaffSecretEdit(StaffValueAction Action, string Value)
{
    /// <summary>Leaves the stored value.</summary>
    public static StaffSecretEdit Keep { get; } = new(StaffValueAction.Keep, string.Empty);

    /// <summary>Removes the stored value.</summary>
    public static StaffSecretEdit Clear { get; } = new(StaffValueAction.Clear, string.Empty);

    /// <summary>Stores <paramref name="value"/>.</summary>
    public static StaffSecretEdit Set(string value) => new(StaffValueAction.Set, value);

    /// <summary>Never prints the value.</summary>
    public override string ToString() => this.Action.ToString();
}

/// <summary>Papers section as read.</summary>
public sealed record StaffPapers(StaffPaperKind Kind, bool HasIdNumber, int IssueDate, string IssuePlace, int Expiry);

/// <summary>Papers section as saved.</summary>
public sealed record StaffPapersEdit(StaffPaperKind Kind, StaffSecretEdit IdNumber, int IssueDate = 0, string IssuePlace = "", int Expiry = 0);

/// <summary>Work section; <see cref="ManagerName"/> is read only.</summary>
public sealed record StaffWork(
    string EmployeeCode = "",
    string Position = "",
    string Department = "",
    int StartDate = 0,
    string Qualification = "",
    string SkillGrade = "",
    Guid ManagerRecordId = default,
    string ManagerName = "");

/// <summary>Pay and insurance section as read.</summary>
public sealed record StaffPayInsurance(
    StaffSocialInsurance SocialInsurance,
    int SocialInsuranceSince,
    bool HasTaxCode,
    string Bank,
    bool HasAccountNumber);

/// <summary>Pay and insurance section as saved.</summary>
public sealed record StaffPayInsuranceEdit(
    StaffSocialInsurance SocialInsurance,
    int SocialInsuranceSince,
    StaffSecretEdit TaxCode,
    string Bank,
    StaffSecretEdit AccountNumber);

/// <summary>Leaving date and reason.</summary>
public sealed record StaffLeaving(int Date = 0, string Reason = "");

/// <summary>A contract, or an annex when <see cref="ContractRowId"/> names one.</summary>
public sealed record StaffContract(
    Guid RowId,
    Guid ContractRowId = default,
    StaffContractType Type = StaffContractType.NotGiven,
    string Number = "",
    int SigningDate = 0,
    int Expiry = 0);

/// <summary>A pay row as read.</summary>
public sealed record StaffPayRow(Guid RowId, int EffectiveDate, bool HasSalary, string PayGrade);

/// <summary>A pay row as saved.</summary>
public sealed record StaffPayEdit(Guid RowId, int EffectiveDate, StaffValueAction SalaryAction, long Salary, string PayGrade = "")
{
    /// <summary>Never prints the salary.</summary>
    public override string ToString() => $"{nameof(StaffPayEdit)} {this.RowId}";
}

/// <summary>An event.</summary>
public sealed record StaffEvent(Guid RowId, StaffEventKind Kind, int Date, string Text);

/// <summary>Days off and overtime hours of one year, in tenths.</summary>
public sealed record StaffYear(Guid RowId, int Year, int DaysOffTenths, int OvertimeTenths);

/// <summary>One staff record, without any protected value.</summary>
public sealed record StaffRecordSnapshot(
    Guid RecordId,
    long Version,
    StaffProtectionState Protection,
    Guid AccountMemberId,
    string AccountName,
    bool RemovableAsMistake,
    bool RetentionOver,
    StaffPersonal Personal,
    StaffPapers Papers,
    StaffWork Work,
    StaffPayInsurance PayInsurance,
    StaffLeaving Leaving,
    IReadOnlyList<StaffContract> Contracts,
    IReadOnlyList<StaffPayRow> Pay,
    IReadOnlyList<StaffEvent> Events,
    IReadOnlyList<StaffYear> Years,
    StaffMissingFields Missing);

/// <summary>One opened salary; <see cref="Readable"/> is <see langword="false"/> when the stored value does not open.</summary>
public sealed record StaffSalary(Guid RowId, long Amount, bool Readable)
{
    /// <summary>Never prints the salary.</summary>
    public override string ToString() => $"{nameof(StaffSalary)} {this.RowId}";
}

/// <summary>The answer to opening a protected value.</summary>
public sealed record StaffRevealOutcome(OpStatus Status, string Value, IReadOnlyList<StaffSalary> Salaries)
{
    /// <summary>Never prints the values.</summary>
    public override string ToString() => $"{nameof(StaffRevealOutcome)} {this.Status}";
}

/// <summary>
/// Which people to list. With <paramref name="RecordId"/> or <paramref name="AccountMemberId"/> the answer is that one person,
/// or nobody, and the other filters do not apply.
/// </summary>
public sealed record PeopleQuery(
    string Search = "",
    StaffEmploymentFilter Employment = StaffEmploymentFilter.All,
    bool MissingOnly = false,
    int ContractExpiringDays = 0,
    bool RetentionOverOnly = false,
    PeopleSignInFilter SignIn = PeopleSignInFilter.All,
    Guid RecordId = default,
    Guid AccountMemberId = default,
    PeopleCursor? After = null)
{
    /// <summary>The page by number, from 1; 0 reads by cursor.</summary>
    public int Page { get; init; }

    /// <summary>Most rows of a page, at most 100; 0 for the usual 50.</summary>
    public int Limit { get; init; }

    /// <summary>The order of numbered pages.</summary>
    public PeopleSort Sort { get; init; }

    /// <summary>Largest first, on numbered pages.</summary>
    public bool Descending { get; init; }

    /// <summary>Only this department; empty for all.</summary>
    public string Department { get; init; } = string.Empty;

    /// <summary>Only accounts that hold this role; empty for all.</summary>
    public Guid RoleId { get; init; }

    /// <summary>These accounts (at most 100) and nothing else; empty for the list.</summary>
    public IReadOnlyList<Guid> AccountIds { get; init; } = [];

    /// <summary>Never prints the search text, the department or a name.</summary>
    public override string ToString() => nameof(PeopleQuery);
}

/// <summary>Where a page of people ended.</summary>
public sealed record PeopleCursor(string Name, Guid RecordId, Guid AccountId);

/// <summary>
/// One person. An empty <see cref="AccountMemberId"/> is a person who does not sign in; <see cref="Account"/> is there for a
/// caller with the administrative list right.
/// </summary>
public sealed record PersonRow(
    Guid RecordId,
    Guid AccountMemberId,
    string Name,
    string AccountName,
    string AccountEmail,
    string ContactEmail,
    string EmployeeCode,
    string Position,
    string Department,
    int LeavingDate,
    int ContractExpiry,
    StaffMissingFields Missing,
    AdminMemberSnapshot? Account,
    Guid AccountAvatarObjectId = default)
{
    /// <summary>Day work began as <c>yyyymmdd</c>; 0 for none.</summary>
    public int StartDate { get; init; }
}

/// <summary>One page of people; <see cref="Next"/> is null on the last one.</summary>
public sealed record PeoplePage(StaffProtectionState Protection, IReadOnlyList<PersonRow> People, PeopleCursor? Next)
{
    /// <summary>How many people match, on a numbered page.</summary>
    public PagedTotal Total { get; init; }

    /// <summary>The departments of the records, the most used first, on a numbered page of a reader of records.</summary>
    public IReadOnlyList<string> Departments { get; init; } = [];
}

/// <summary>The account to make for a person who has a record.</summary>
public sealed record SignInGrant(
    string Email,
    string DisplayName,
    string Password,
    bool MustChangePassword,
    IReadOnlyList<RoleGrantWire> RoleGrants)
{
    /// <summary>Never prints the password, the e-mail or the name.</summary>
    public override string ToString() => nameof(SignInGrant);
}

/// <summary>The answer to giving a person an account.</summary>
public sealed record GiveSignInOutcome(OpStatus Status, Guid MemberId, int MinPasswordLength);
