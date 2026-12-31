// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Chat.Board;
using Nx.Abstractions.Realtime;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Host.Internal;

namespace Nx.Host.Reminders;

/// <summary>
/// Fires the reminders of room boards whose time came. The line that results is published after it is committed.
/// </summary>
internal sealed class ReminderWorker(
    IRoomBoardStore store,
    IChatRealtimeNotifier realtime,
    Func<CancellationToken, Task<IReadOnlyList<OrganizationId>>> listOrganizations,
    TimeProvider time,
    ILogger logger)
    : DueWorker<DueReminder, MessageRecord>(listOrganizations, time)
{
    protected override Task<IReadOnlyList<DueReminder>> ListDueAsync(OrganizationId organization, DateTimeOffset now, DueReminder? after, int limit, CancellationToken ct)
        => store.ListDueRemindersAsync(organization, now, after, limit, ct);

    protected override Task<MessageRecord?> FireAsync(OrganizationId organization, DueReminder due, DateTimeOffset now, CancellationToken ct)
        => store.FireReminderAsync(organization, due, now, ct);

    protected override void PassFailed(Guid organizationId, string exceptionType)
        => logger.ReminderPassFailed(organizationId, exceptionType);

    protected override void ItemFailed(OrganizationId organization, DueReminder due, string exceptionType)
        => logger.ReminderFailed(organization.Value, due.ItemId.Value, exceptionType);

    // Committed: the publish is not cancelled with the worker.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The reminder is fired; clients that miss the event sync the line.")]
    protected override async Task TellAsync(OrganizationId organization, DueReminder due, MessageRecord fired)
    {
        try
        {
            await realtime.PublishRoomMessageCreatedAsync(organization, fired, excludeConnectionKey: null, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.ReminderNotAnnounced(organization.Value, due.ItemId.Value, ex.GetType().Name);
        }
    }
}
