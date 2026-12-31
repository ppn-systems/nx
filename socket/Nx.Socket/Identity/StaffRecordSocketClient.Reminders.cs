// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Contracts.Identity.StaffRecords.C2S;
using Nx.Contracts.Identity.StaffRecords.S2C;
using Nx.Socket.Connection;

namespace Nx.Socket.Identity;

// Reminders of what is due.
internal sealed partial class StaffRecordSocketClient
{
    /// <inheritdoc />
    public async Task<(OpStatus Status, StaffReminderSummary? Summary)> CountRemindersAsync(CancellationToken ct = default)
    {
        try
        {
            return await _channel.RequestPooledAsync<CountStaffReminders, CountStaffRemindersReply, (OpStatus, StaffReminderSummary?)>(
                static _ => { },
                ToSummary,
                ct,
                RequestRetryMode.Idempotent).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return (RequestRejectionMapper.ToStatus(ex), null);
        }
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, StaffReminderList? List)> ListRemindersAsync(StaffReminderPageQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        try
        {
            return await _channel.RequestPooledAsync<ListStaffReminders, ListStaffRemindersReply, (OpStatus, StaffReminderList?)>(
                req => Populate(req, query),
                ToReminders,
                ct,
                RequestRetryMode.Idempotent).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return (RequestRejectionMapper.ToStatus(ex), null);
        }
    }

    /// <inheritdoc />
    public Task<OpStatus> SetReminderHiddenAsync(Guid recordId, StaffReminderKind kind, int dueDate, bool hidden, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetStaffReminderHidden>(
            req =>
            {
                req.RecordId = recordId;
                req.Kind = kind;
                req.DueDate = dueDate;
                req.Hidden = hidden;
            },
            ct);

    internal static void Populate(ListStaffReminders req, StaffReminderPageQuery query)
    {
        req.Kind = query.Kind;
        req.HiddenOnly = query.HiddenOnly;
        req.AfterDueDate = query.AfterDueDate;
        req.AfterRecordId = query.AfterRecordId;
        req.AfterKind = query.AfterKind;
    }

    internal static (OpStatus Status, StaffReminderSummary? Summary) ToSummary(CountStaffRemindersReply reply)
        => reply.Status != OpStatus.Ok
            ? (reply.Status, null)
            : (reply.Status, new StaffReminderSummary(
                reply.Today,
                reply.Silence,
                [.. reply.Counts.Select(static c => new StaffReminderTally(c.Kind, c.Due, c.Over, c.Hidden))]));

    internal static (OpStatus Status, StaffReminderList? List) ToReminders(ListStaffRemindersReply reply)
        => reply.Status != OpStatus.Ok
            ? (reply.Status, null)
            : (reply.Status, new StaffReminderList(
                reply.Today,
                [.. reply.Rows.Select(static r => new StaffReminder(
                    r.RecordId, r.Name, r.EmployeeCode, r.Kind, r.Probation, r.DueDate, r.HiddenUntil, r.ReturnsOn))],
                reply.HasMore));
}
