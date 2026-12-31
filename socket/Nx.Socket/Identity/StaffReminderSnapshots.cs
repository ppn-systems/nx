// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity.StaffRecords;

namespace Nx.Socket.Identity;

/// <summary>The figures of one kind of reminder.</summary>
public sealed record StaffReminderTally(StaffReminderKind Kind, int Due, int Over, int Hidden);

/// <summary>What is due. <see cref="Today"/> is the server's date as <c>yyyymmdd</c>.</summary>
public sealed record StaffReminderSummary(int Today, StaffReminderSilence Silence, IReadOnlyList<StaffReminderTally> Kinds);

/// <summary>Which reminders to list; the cursor is empty for the first page.</summary>
public sealed record StaffReminderPageQuery(
    StaffReminderKind Kind = StaffReminderKind.NotGiven,
    bool HiddenOnly = false,
    int AfterDueDate = 0,
    Guid AfterRecordId = default,
    StaffReminderKind AfterKind = StaffReminderKind.NotGiven);

/// <summary>One reminder; its dates are <c>yyyymmdd</c>.</summary>
public sealed record StaffReminder(
    Guid RecordId,
    string Name,
    string EmployeeCode,
    StaffReminderKind Kind,
    bool Probation,
    int DueDate,
    int HiddenUntil,
    int ReturnsOn);

/// <summary>One page of reminders, with the server's date.</summary>
public sealed record StaffReminderList(int Today, IReadOnlyList<StaffReminder> Rows, bool HasMore);
