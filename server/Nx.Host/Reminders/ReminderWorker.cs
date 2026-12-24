// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Realtime;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Host.Internal;

namespace Nx.Host.Reminders;

/// <summary>
/// Fires the reminders of room boards whose time came: every <see cref="Interval"/>, and once at start-up. What has fired
/// is recorded in the database, so nothing fires twice; the line that results is published after it is committed.
/// </summary>
internal sealed class ReminderWorker(
    IRoomBoardStore store,
    IChatRealtimeNotifier realtime,
    Func<CancellationToken, Task<IReadOnlyList<OrganizationId>>> listOrganizations,
    TimeProvider time,
    ILogger logger)
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    /// <summary>How many due reminders of one organization a pass reads.</summary>
    internal const int MaxHandledPerPass = 200;

    /// <summary>After this many failed reminders a pass leaves the organization until the next one.</summary>
    internal const int MaxFailedPerPass = 20;

    // Where the next pass of an organization goes on, after one that stopped on failures.
    private readonly Dictionary<OrganizationId, DueReminder> _resumeAfter = [];

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            using PeriodicTimer timer = new(Interval, time);
            do
            {
                await this.RunPassAsync(ct).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }
    }

    /// <summary>One pass over every organization; one failing organization never stops the others.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing pass must not stop the periodic loop or the other organizations.")]
    internal async Task RunPassAsync(CancellationToken ct)
    {
        try
        {
            foreach (OrganizationId organization in await listOrganizations(ct).ConfigureAwait(false))
            {
                try
                {
                    await this.FireDueAsync(organization, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    logger.ReminderPassFailed(organization.Value, ex.GetType().Name);
                }
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            logger.ReminderPassFailed(Guid.Empty, ex.GetType().Name);
        }
    }

    // Oldest due first. A pass that stops on failures is gone on with after the last one, so that reminders that fail
    // every time do not hold back those behind them; the pass after the end starts with the oldest again.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A reminder that fails must not hold back the later ones.")]
    private async Task FireDueAsync(OrganizationId organization, CancellationToken ct)
    {
        DueReminder? after = _resumeAfter.TryGetValue(organization, out DueReminder resume) ? resume : null;
        IReadOnlyList<DueReminder> due = await store
            .ListDueRemindersAsync(organization, time.GetUtcNow(), after, MaxHandledPerPass, ct)
            .ConfigureAwait(false);
        _ = _resumeAfter.Remove(organization);

        int failed = 0;
        for (int i = 0; i < due.Count && failed < MaxFailedPerPass; i++)
        {
            DueReminder reminder = due[i];
            MessageRecord? line;
            try
            {
                line = await store.FireReminderAsync(organization, reminder, time.GetUtcNow(), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                logger.ReminderFailed(organization.Value, reminder.ItemId.Value, ex.GetType().Name);
                if (++failed == MaxFailedPerPass)
                {
                    _resumeAfter[organization] = reminder;
                }

                continue;
            }

            if (line is not null)
            {
                await this.AnnounceAsync(organization, reminder, line).ConfigureAwait(false);
            }
        }
    }

    // Committed: the publish is not cancelled with the worker.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The reminder is fired; clients that miss the event sync the line.")]
    private async Task AnnounceAsync(OrganizationId organization, DueReminder reminder, MessageRecord line)
    {
        try
        {
            await realtime.PublishRoomMessageCreatedAsync(organization, line, excludeConnectionKey: null, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.ReminderNotAnnounced(organization.Value, reminder.ItemId.Value, ex.GetType().Name);
        }
    }
}
