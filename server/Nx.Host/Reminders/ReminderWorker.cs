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

    /// <summary>How many reminders of one organization a pass fires at most; a failed one takes no place among them.</summary>
    internal const int MaxHandledPerPass = 200;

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

    // Oldest due first, read in pages after the last one seen, so that one that fails is passed over and not met again
    // until the next pass.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A reminder that fails must not hold back the later ones.")]
    private async Task FireDueAsync(OrganizationId organization, CancellationToken ct)
    {
        DateTimeOffset dueBy = time.GetUtcNow();
        DueReminder? after = null;
        int handled = 0;
        IReadOnlyList<DueReminder> page;
        do
        {
            page = await store.ListDueRemindersAsync(organization, dueBy, after, MaxHandledPerPass, ct).ConfigureAwait(false);
            for (int i = 0; i < page.Count && handled < MaxHandledPerPass; i++)
            {
                DueReminder reminder = page[i];
                after = reminder;
                try
                {
                    MessageRecord? line = await store.FireReminderAsync(organization, reminder, time.GetUtcNow(), ct).ConfigureAwait(false);
                    handled++;
                    if (line is not null)
                    {
                        // Committed: the publish is not cancelled with the worker.
                        await realtime.PublishRoomMessageCreatedAsync(organization, line, excludeConnectionKey: null, CancellationToken.None).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    logger.ReminderFailed(organization.Value, reminder.ItemId.Value, ex.GetType().Name);
                }
            }
        }
        while (page.Count == MaxHandledPerPass && handled < MaxHandledPerPass);
    }
}
