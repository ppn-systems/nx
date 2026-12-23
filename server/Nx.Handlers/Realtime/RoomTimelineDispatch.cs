// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Codec.Pooling;
using Nalix.Runtime.Extensions;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Handlers.Internal;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

internal sealed class RoomTimelineDispatch : IAsyncDisposable
{
    private readonly IConnectionHub _hub;
    private readonly IConnectionBroadcaster _broadcaster;
    private readonly IConnectionGroupRegistry _groups;
    private readonly ConnectionRegistry _registry;
    private readonly RealtimeFailureLog _failures;
    private readonly RoomDispatcherRegistry _rooms;

    public RoomTimelineDispatch(IConnectionHub hub, IConnectionBroadcaster broadcaster, IConnectionGroupRegistry groups, ConnectionRegistry registry, RealtimeFailureLog? failures = null)
    {
        _hub = hub;
        _broadcaster = broadcaster;
        _groups = groups;
        _registry = registry;
        _failures = failures ?? RealtimeFailureLog.Disabled;
        _rooms = new RoomDispatcherRegistry(this.DispatchRoomTimelineAsync);
    }

    internal int ActiveRoomCount => _rooms.ActiveCount;

    public Task EnqueueAsync(
        OrganizationId organizationId,
        MessageRecord message,
        MessageHiddenMembers hiddenFrom,
        RoomTimelineEventKind kind,
        ulong? excludeConnectionKey,
        CancellationToken ct)
        => _rooms.EnqueueAsync(organizationId, message, hiddenFrom, kind, excludeConnectionKey, ct);

    public ValueTask DisposeAsync() => _rooms.DisposeAsync();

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
            packet.Kind = item.Kind;
            packet.Message = ChatWireMapper.ToWireMessage(message);

            string groupName = RealtimeGroupNames.Room(item.OrganizationId, message.RoomId);
            IConnection? excluded = item.ExcludeConnectionKey is { } excludeId
                ? _hub.GetConnection(excludeId)
                : null;

            if (item.HiddenFrom.MemberIds.Count > 0)
            {
                await this.SendWithoutHiddenMembersAsync(item, groupName, excluded, packet).ConfigureAwait(false);
            }
            else if (excluded is not null && !excluded.IsDisposed)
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

    // A multicast leaves out one connection at most, so a change that some members may not see is sent to each connection of the room
    // group in turn. It runs inside the room's ordered dispatch like the multicast does.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort timeline push: one broken connection must not keep the others from the event.")]
    private async Task SendWithoutHiddenMembersAsync(
        RoomTimelineWorkItem item,
        string groupName,
        IConnection? excluded,
        RoomTimelineEvent packet)
    {
        HashSet<ulong> skipped = [];
        IReadOnlyList<MemberId> hidden = item.HiddenFrom.MemberIds;
        for (int i = 0; i < hidden.Count; i++)
        {
            IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(item.OrganizationId, hidden[i]);
            for (int j = 0; j < connections.Count; j++)
            {
                _ = skipped.Add(connections[j].ConnectionId);
            }
        }

        if (excluded is not null)
        {
            _ = skipped.Add(excluded.ConnectionId);
        }

        foreach (IConnection connection in _groups.GetGroupMembers(groupName))
        {
            if (connection.IsDisposed || skipped.Contains(connection.ConnectionId))
            {
                continue;
            }

            try
            {
                await connection.SendAsync(packet, true, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _failures.Report(RealtimeOperation.RoomTimeline, item.OrganizationId, ex);
            }
        }
    }
}
