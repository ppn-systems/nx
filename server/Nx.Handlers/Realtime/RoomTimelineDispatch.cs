// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Codec.Pooling;
using Nalix.Runtime.Extensions;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.S2C;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Handlers.Internal;

namespace Nx.Handlers.Realtime;

internal sealed class RoomTimelineDispatch : IAsyncDisposable
{
    private readonly IConnectionHub _hub;
    private readonly IConnectionBroadcaster _broadcaster;
    private readonly IConnectionGroupRegistry _groups;
    private readonly RealtimeFailureLog _failures;
    private readonly ConcurrentDictionary<(OrganizationId OrganizationId, RoomId RoomId), RoomSerialDispatcher> _roomDispatchers = new();

    public RoomTimelineDispatch(IConnectionHub hub, IConnectionBroadcaster broadcaster, IConnectionGroupRegistry groups, RealtimeFailureLog? failures = null)
    {
        _hub = hub;
        _broadcaster = broadcaster;
        _groups = groups;
        _failures = failures ?? RealtimeFailureLog.Disabled;
    }

    public Task EnqueueAsync(
        OrganizationId organizationId,
        MessageRecord message,
        ulong? excludeConnectionKey,
        CancellationToken ct)
    {
        RoomSerialDispatcher dispatcher = _roomDispatchers.GetOrAdd(
            (organizationId, message.RoomId),
            _ => new RoomSerialDispatcher(this.DispatchRoomTimelineAsync));

        return dispatcher.EnqueueAsync(organizationId, message, excludeConnectionKey, ct);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (RoomSerialDispatcher dispatcher in _roomDispatchers.Values)
        {
            await dispatcher.DisposeAsync().ConfigureAwait(false);
        }

        _roomDispatchers.Clear();
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort timeline push; clients recover gaps via SyncRoom.")]
    private async Task DispatchRoomTimelineAsync(RoomTimelineWorkItem item)
    {
        try
        {
            using PacketScope<RoomTimelineEvent> lease = PacketFactory<RoomTimelineEvent>.Acquire();
            RoomTimelineEvent packet = lease.Value;
            MessageRecord message = item.Message;

            packet.RoomId = message.RoomId.Value;
            packet.RoomSeq = message.RoomSeq;
            packet.Kind = RoomTimelineEventKind.MessageCreated;
            packet.Message = ChatWireMapper.ToWireMessage(message);

            string groupName = RealtimeGroupNames.Room(item.OrganizationId, message.RoomId);
            IConnection? excluded = item.ExcludeConnectionKey is { } excludeId
                ? _hub.GetConnection(excludeId)
                : null;

            if (excluded is not null && !excluded.IsDisposed)
            {
                await _broadcaster
                    .MulticastExceptAsync(_groups, groupName, excluded, packet, true, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            else
            {
                await _broadcaster
                    .MulticastAsync(_groups, groupName, packet, true, CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.RoomTimeline, item.OrganizationId, ex);
        }
    }
}
