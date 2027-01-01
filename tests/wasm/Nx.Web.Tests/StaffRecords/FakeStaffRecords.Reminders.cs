// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Web.Tests.StaffRecords;

// What is due. The fake holds the items a test enters; a term that is over is not worked out from the records.
internal sealed partial class FakeStaffRecords
{
    /// <summary>Gets the server's date as <c>yyyymmdd</c>.</summary>
    public int Today { get; set; } = 20261223;

    public StaffReminderSilence Silence { get; set; }

    /// <summary>Gets the items due, hidden ones included.</summary>
    public List<StaffReminder> Due { get; } = [];

    public void Remind(Guid record, string name, StaffReminderKind kind, int due, bool probation = false, int hiddenUntil = 0)
        => this.Due.Add(new StaffReminder(record, name, string.Empty, kind, probation, due, hiddenUntil, hiddenUntil == 0 ? 20270101 : 0));

    private void Reminders(IStaffRecordSocketClient client)
    {
        _ = client.CountRemindersAsync(default).ReturnsForAnyArgs(_ => Task.FromResult((
            OpStatus.Ok,
            (StaffReminderSummary?)new StaffReminderSummary(this.Silence,
            [
                .. this.Due.GroupBy(static i => i.Kind).Select(g => new StaffReminderTally(
                    g.Key,
                    g.Count(static i => i.HiddenUntil == 0),
                    g.Count(i => i.HiddenUntil == 0 && i.DueDate < this.Today),
                    g.Count(static i => i.HiddenUntil != 0))),
            ]))));
        _ = client.ListRemindersAsync(default!, default).ReturnsForAnyArgs(call =>
        {
            bool hidden = call.ArgAt<StaffReminderPageQuery?>(0)?.HiddenOnly == true;
            return Task.FromResult((
                OpStatus.Ok,
                (StaffReminderList?)new StaffReminderList(
                    this.Today, [.. this.Due.Where(i => i.HiddenUntil != 0 == hidden).OrderBy(static i => i.DueDate)], false)));
        });
        _ = client.SetReminderHiddenAsync(default, default, default, default, default).ReturnsForAnyArgs(call =>
        {
            int at = this.Due.FindIndex(i => i.RecordId == call.ArgAt<Guid>(0) && i.Kind == call.ArgAt<StaffReminderKind>(1));
            if (at < 0 || this.Due[at].DueDate != call.ArgAt<int>(2))
            {
                return Task.FromResult(OpStatus.Stale);
            }

            bool hide = call.ArgAt<bool>(3);
            this.Due[at] = this.Due[at] with { HiddenUntil = hide ? 20270101 : 0, ReturnsOn = hide ? 0 : 20270101 };
            return Task.FromResult(OpStatus.Ok);
        });
    }
}
