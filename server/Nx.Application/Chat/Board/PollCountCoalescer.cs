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
using Nx.Application.Internal;
using Nx.Domain.Identifiers;

namespace Nx.Application.Chat.Board;

/// <summary>
/// Pushes a voted poll's counts to its room at most once per <see cref="Interval"/>: the first vote marks the poll, and when the
/// interval ends the counts are read once. One organization lives on one node (D8), so the marks are in memory; a push lost in a
/// restart is repaired when the client asks for its polls again.
/// </summary>
internal sealed class PollCountCoalescer
{
    /// <summary>The shortest time between two pushes of one poll.</summary>
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private readonly IPollStore _store;
    private readonly IPollRealtimeNotifier _notifier;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly Dictionary<(OrganizationId Organization, MessageId Message), ITimer> _marks = [];

    internal PollCountCoalescer(IPollStore store, IPollRealtimeNotifier notifier, TimeProvider time, ILogger logger)
    {
        _store = store;
        _notifier = notifier;
        _time = time;
        _logger = logger;
    }

    /// <summary>Marks a poll after a committed vote. A poll that is already marked needs nothing.</summary>
    internal void Mark(OrganizationId organizationId, RoomId roomId, MessageId messageId)
    {
        lock (_gate)
        {
            (OrganizationId, MessageId) key = (organizationId, messageId);
            if (!_marks.ContainsKey(key))
            {
                ITimer timer = _time.CreateTimer(
                    _ => _ = this.PushAsync(organizationId, roomId, messageId),
                    null,
                    Timeout.InfiniteTimeSpan,
                    Timeout.InfiniteTimeSpan);
                _marks[key] = timer;
                _ = timer.Change(Interval, Timeout.InfiniteTimeSpan);
            }
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A push is best effort and runs on a timer; clients ask for their polls again.")]
    private async Task PushAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId)
    {
        // The mark goes before the read, so a vote cast during the read gets a push of its own.
        lock (_gate)
        {
            if (_marks.Remove((organizationId, messageId), out ITimer? timer))
            {
                timer.Dispose();
            }
        }

        try
        {
            if (await _store.ReadForPushAsync(organizationId, roomId, messageId, CancellationToken.None).ConfigureAwait(false) is { } snapshot)
            {
                await _notifier
                    .PublishPollChangedAsync(organizationId, roomId, messageId, snapshot.Poll, snapshot.HiddenFrom, CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.PollPushFailed(organizationId.Value, roomId.Value, messageId.Value, ex.GetType().Name);
        }
    }
}
