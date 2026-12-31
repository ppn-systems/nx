// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Contracts.Chat.Messages;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;

namespace Nx.Handlers.Realtime;

/// <summary>
/// Serial executor for one room: items run strictly one at a time in enqueue order. The pump exists only while
/// work is queued or in flight; once the backlog drains the dispatcher retires and refuses further work.
/// </summary>
internal sealed class RoomSerialDispatcher
{
    private readonly Lock _gate = new();
    private readonly Queue<RoomTimelineWorkItem> _queue = new();
    private readonly Func<RoomTimelineWorkItem, Task> _worker;
    private readonly Action<RoomSerialDispatcher> _onRetired;
    private bool _running;
    private bool _retired;
    private int _retiredNotified;
    private Task _pumpTask = Task.CompletedTask;

    public RoomSerialDispatcher(Func<RoomTimelineWorkItem, Task> worker, Action<RoomSerialDispatcher> onRetired)
    {
        _worker = worker;
        _onRetired = onRetired;
    }

    /// <summary>Queues one item; returns <see langword="false"/> (nothing queued) when this dispatcher has retired.</summary>
    public bool TryEnqueue(
        OrganizationId organizationId,
        MessageRecord message,
        MessageHiddenMembers hiddenFrom,
        RoomTimelineEventKind kind,
        ulong? excludeConnectionKey,
        CancellationToken ct,
        out Task completion)
    {
        TaskCompletionSource tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RoomTimelineWorkItem item = new(organizationId, message, hiddenFrom, kind, excludeConnectionKey, tcs);

        lock (_gate)
        {
            if (_retired)
            {
                completion = Task.CompletedTask;
                return false;
            }

            _queue.Enqueue(item);
            if (!_running)
            {
                _running = true;
                _pumpTask = Task.Run(this.PumpAsync);
            }
        }

        completion = ct.CanBeCanceled ? tcs.Task.WaitAsync(ct) : tcs.Task;
        return true;
    }

    /// <summary>Gets a task that completes when the pump has ended (never faults).</summary>
    public Task WhenIdleAsync()
    {
        Task pump;
        lock (_gate)
        {
            pump = _pumpTask;
        }

        return Task.WhenAny(pump);
    }

    private async Task PumpAsync()
    {
        RoomTimelineWorkItem? current = null;
        try
        {
            lock (_gate)
            {
                current = _queue.Dequeue();
            }

            while (true)
            {
                Exception? fault = null;
                try
                {
                    await _worker(current).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    fault = ex;
                }

                RoomTimelineWorkItem? next = null;
                lock (_gate)
                {
                    if (_queue.Count == 0)
                    {
                        _retired = true;
                        _running = false;
                    }
                    else
                    {
                        next = _queue.Dequeue();
                    }
                }

                // Retire (leave the registry) before the last item's Completion is observable.
                if (next is null)
                {
                    this.NotifyRetired();
                }

                _ = fault is null ? current.Completion.TrySetResult() : current.Completion.TrySetException(fault);
                current = null;
                if (next is null)
                {
                    return;
                }

                current = next;
            }
        }
        finally
        {
            this.AbortRemaining(current);
        }
    }

    private void AbortRemaining(RoomTimelineWorkItem? inFlight)
    {
        RoomTimelineWorkItem[] drained;
        lock (_gate)
        {
            _retired = true;
            _running = false;
            drained = [.. _queue];
            _queue.Clear();
        }

        this.NotifyRetired();
        _ = inFlight?.Completion.TrySetCanceled();
        foreach (RoomTimelineWorkItem item in drained)
        {
            _ = item.Completion.TrySetCanceled();
        }
    }

    private void NotifyRetired()
    {
        if (Interlocked.Exchange(ref _retiredNotified, 1) == 0)
        {
            _onRetired(this);
        }
    }
}
