// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identity.Audit;

namespace Nx.Domain.Identity.StaffRecords;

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
