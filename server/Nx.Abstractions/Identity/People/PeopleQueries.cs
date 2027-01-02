// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Common;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.StaffRecords;

namespace Nx.Abstractions.Identity.People;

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
