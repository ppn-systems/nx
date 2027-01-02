// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Common;
using Nx.Domain.Identity.Members;

namespace Nx.Domain.Identity.People;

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
