// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity.Audit;

/// <summary>Filter and keyset cursor for listing the organization audit log (newest first).</summary>
public sealed record AuditLogQuery
{
    /// <summary>Only entries by this actor.</summary>
    public MemberId? ActorMemberId { get; init; }

    /// <summary>Only entries of this action; <see cref="AuditAction.None"/> means any.</summary>
    public AuditAction Action { get; init; }

    /// <summary>Only entries targeting this member.</summary>
    public MemberId? TargetMemberId { get; init; }

    /// <summary>Inclusive lower bound on <c>created_at</c>.</summary>
    public DateTimeOffset? FromUtc { get; init; }

    /// <summary>Exclusive upper bound on <c>created_at</c>.</summary>
    public DateTimeOffset? ToUtc { get; init; }

    /// <summary>Keyset cursor: only entries with an id lower than this (older, UUIDv7).</summary>
    public Guid? BeforeId { get; init; }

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
