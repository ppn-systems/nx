// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identity.StaffRecords;

namespace Nx.Application.Identity.StaffRecords;

/// <summary>
/// What is due on staff records: computed on read, by the server's date. Nothing is sent and nothing runs by itself.
/// </summary>
public sealed class StaffReminderService : IStaffReminderService
{
    private readonly IStaffReminderStore _store;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="StaffReminderService"/>.</summary>
    public StaffReminderService(IStaffReminderStore store, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);

        _store = store;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, DateOnly Today, StaffReminderCounts? Counts)> CountRemindersAsync(
        RequestContext context,
        CancellationToken ct = default)
    {
        if (!StaffRecordAccess.MayRead(context))
        {
            return (OpStatus.Forbidden, default, null);
        }

        DateOnly today = DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime);
        return (OpStatus.Ok, today, await _store.CountRemindersAsync(context.OrganizationId, today, ct).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task<StaffReminderListOutcome> ListRemindersAsync(
        RequestContext context,
        StaffReminderQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!StaffRecordAccess.MayRead(context))
        {
            return StaffReminderListOutcome.Refused(OpStatus.Forbidden);
        }

        if (!Enum.IsDefined(query.Kind)
            || !Enum.IsDefined(query.AfterKind)
            || !StaffRecordPolicy.TryReadDate(query.AfterDueDate, out DateOnly? after))
        {
            return StaffReminderListOutcome.Refused(OpStatus.Invalid);
        }

        DateOnly today = DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime);
        StaffReminderPage page = await _store
            .ListRemindersAsync(
                context.OrganizationId,
                new StaffReminderFilter(
                    query.Kind,
                    query.HiddenOnly,
                    after is { } due ? (due, query.AfterRecordId, query.AfterKind) : null,
                    today,
                    StaffRecordPolicy.PageSize),
                ct)
            .ConfigureAwait(false);
        return new StaffReminderListOutcome(
            OpStatus.Ok,
            today,
            [.. page.Rows.Select(row => new StaffReminderItem(
                row,
                row.HiddenUntil is null && MayHide(context, row.Kind)
                    ? StaffRecordPolicy.ReminderReturn(row.Kind, row.Due, today)
                    : null))],
            page.HasMore);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetReminderHiddenAsync(
        RequestContext context,
        Guid recordId,
        StaffReminderKind kind,
        int dueDate,
        bool hidden,
        CancellationToken ct = default)
    {
        if (!StaffRecordAccess.MayManage(context))
        {
            return OpStatus.Forbidden;
        }

        if (recordId == Guid.Empty
            || kind == StaffReminderKind.NotGiven
            || !Enum.IsDefined(kind)
            || !StaffRecordPolicy.TryReadDate(dueDate, out DateOnly? seen)
            || seen is null)
        {
            return OpStatus.Invalid;
        }

        // Whoever cannot delete must not hide the term from everybody who can.
        if (!MayHide(context, kind))
        {
            return OpStatus.Forbidden;
        }

        DateTimeOffset now = _time.GetUtcNow();
        DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
        return await _store
            .ChangeReminderAsync(
                context.OrganizationId,
                recordId,
                kind,
                today,
                item =>
                {
                    if (item is null || item.Due != seen)
                    {
                        return new StaffReminderDecision(OpStatus.Stale);
                    }

                    // Asked for what is so already: nothing moves, the day of return included.
                    if (hidden == (item.HiddenUntil is not null))
                    {
                        return new StaffReminderDecision(OpStatus.Ok);
                    }

                    DateOnly? until = hidden ? StaffRecordPolicy.ReminderReturn(kind, item.Due, today) : null;
                    return hidden && until is null
                        ? new StaffReminderDecision(OpStatus.Conflict)
                        : new StaffReminderDecision(
                            OpStatus.Ok,
                            until,
                            StaffRecordAudit.Entry(
                                context,
                                AuditAction.StaffReminderChanged,
                                recordId,
                                StaffRecordAuditDetail.StaffReminderChanged(ReminderName(kind), StaffRecordPolicy.ToWireDate(until)),
                                now));
                },
                ct)
            .ConfigureAwait(false);
    }

    // A term that is over is hidden only by whoever may delete the record.
    private static bool MayHide(RequestContext context, StaffReminderKind kind)
        => StaffRecordAccess.MayManage(context) && (kind != StaffReminderKind.Retention || context.Permissions.IsOrganizationAdminOrOwner);

    private static string ReminderName(StaffReminderKind kind)
        => kind switch
        {
            StaffReminderKind.Contract => "contract",
            StaffReminderKind.Paper => "paper",
            StaffReminderKind.Retention or StaffReminderKind.NotGiven or _ => "retention",
        };
}
