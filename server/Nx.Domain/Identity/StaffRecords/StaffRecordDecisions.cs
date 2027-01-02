// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Domain.Identity.Audit;

namespace Nx.Domain.Identity.StaffRecords;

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
