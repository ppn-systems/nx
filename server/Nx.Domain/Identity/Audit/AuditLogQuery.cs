// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Common;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity.Audit;

/// <summary>Filter and keyset cursor for listing the organization audit log (newest first).</summary>
public sealed record AuditLogQuery
{
    /// <summary>Only entries by this actor.</summary>
    public MemberId? ActorMemberId { get; init; }

    /// <summary>Only entries of one of these actions; empty means any.</summary>
    public IReadOnlyList<AuditAction> Actions { get; init; } = [];

    /// <summary>Only entries targeting this member.</summary>
    public MemberId? TargetMemberId { get; init; }

    /// <summary>Inclusive lower bound on <c>created_at</c>.</summary>
    public DateTimeOffset? FromUtc { get; init; }

    /// <summary>Exclusive upper bound on <c>created_at</c>.</summary>
    public DateTimeOffset? ToUtc { get; init; }

    /// <summary>Keyset cursor: only entries with an id lower than this (older, UUIDv7).</summary>
    public Guid? BeforeId { get; init; }

    /// <summary>
    /// Keyset cursor: only the entries directly newer than this id, at most <see cref="Limit"/> of those closest to it. Not
    /// together with <see cref="BeforeId"/>.
    /// </summary>
    public Guid? AfterId { get; init; }

    /// <summary>How far the matching entries are counted.</summary>
    public int CountCap { get; init; } = PageTotal.Cap;

    /// <summary>
    /// Whether rows about staff records keep their target id and detail, and the rows that only tie an account to a record
    /// are listed. Off unless the reader may read staff records.
    /// </summary>
    public bool ShowStaffRecords { get; init; }

    /// <summary>
    /// Whether the caller may see whose files a row of the file library is about, and its detail. Set by the service from
    /// the caller's permissions, never from a request.
    /// </summary>
    public bool ShowFileLibrary { get; init; }

    /// <summary>Maximum rows to return.</summary>
    public int Limit { get; init; }
}

/// <summary>A page of the audit log and how many entries match the filters, whatever the cursor.</summary>
/// <param name="Items">The entries, newest first.</param>
/// <param name="Total">The count.</param>
public sealed record AuditLogPage(IReadOnlyList<AuditLogListItem> Items, PageTotal Total);
