// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Contracts.Chat.Messages;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;

namespace Nx.Handlers.Realtime;

/// <summary>
/// Owns one <see cref="RoomSerialDispatcher"/> per <c>(organization, room)</c> that currently has queued or
/// in-flight work. Dispatchers remove themselves when their backlog drains.
/// </summary>
internal sealed class RoomDispatcherRegistry
{
    private readonly ConcurrentDictionary<(OrganizationId OrganizationId, RoomId RoomId), RoomSerialDispatcher> _dispatchers = new();
    private readonly Func<RoomTimelineWorkItem, Task> _worker;
    private readonly Func<Func<RoomTimelineWorkItem, Task>, Action<RoomSerialDispatcher>, RoomSerialDispatcher>? _dispatcherFactory;
    private volatile bool _disposed;

    public RoomDispatcherRegistry(
        Func<RoomTimelineWorkItem, Task> worker,
        Func<Func<RoomTimelineWorkItem, Task>, Action<RoomSerialDispatcher>, RoomSerialDispatcher>? dispatcherFactory = null)
    {
        _worker = worker;
        _dispatcherFactory = dispatcherFactory;
    }

    public int ActiveCount => _dispatchers.Count;

    public Task EnqueueAsync(
        OrganizationId organizationId,
        MessageRecord message,
        MessageHiddenMembers hiddenFrom,
        RoomTimelineEventKind kind,
        ulong? excludeConnectionKey,
        CancellationToken ct)
    {
        if (_disposed)
        {
            return Task.FromCanceled(new CancellationToken(true));
        }

        (OrganizationId OrganizationId, RoomId RoomId) key = (organizationId, message.RoomId);
        while (true)
        {
            RoomSerialDispatcher dispatcher = _dispatchers.GetOrAdd(key, static (k, self) => self.Create(k), this);
            if (dispatcher.TryEnqueue(organizationId, message, hiddenFrom, kind, excludeConnectionKey, ct, out Task completion))
            {
                return completion;
            }

            // Retired between lookup and enqueue: drop exactly that instance and resolve a fresh one.
            this.Remove(key, dispatcher);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        while (!_dispatchers.IsEmpty)
        {
            Task[] pumps = [.. _dispatchers.Values.Select(d => d.WhenIdleAsync())];
            await Task.WhenAll(pumps).ConfigureAwait(false);
            await Task.Yield();
        }
    }

    private RoomSerialDispatcher Create((OrganizationId OrganizationId, RoomId RoomId) key)
        => _dispatcherFactory is null
            ? new(_worker, retired => this.Remove(key, retired))
            : _dispatcherFactory(_worker, retired => this.Remove(key, retired));

    // Value-conditional: a retiring dispatcher can never evict its successor.
    private void Remove((OrganizationId OrganizationId, RoomId RoomId) key, RoomSerialDispatcher dispatcher)
        => _ = _dispatchers.TryRemove(new KeyValuePair<(OrganizationId OrganizationId, RoomId RoomId), RoomSerialDispatcher>(key, dispatcher));
}
