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
                // A multicast leaves out one connection at most, so it gets a view of the group without those who must not receive.
                // The sends stay the broadcaster's: serialized once and concurrent, so a stalled connection does not hold up the rest.
                AllowedConnections allowed = new(_groups, _registry, item.HiddenFrom, excluded);
                await _broadcaster
                    .MulticastAsync(allowed, groupName, packet, true, CancellationToken.None)
                    .ConfigureAwait(false);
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

    /// <summary>
    /// The connections of a group that may receive one event, for a single multicast. It fails closed: a connection whose member
    /// is not known (signed out, being disconnected) is left out. Only the members of a group can be read from it.
    /// </summary>
    private sealed class AllowedConnections : IConnectionGroupRegistry
    {
        private readonly IConnectionGroupRegistry _groups;
        private readonly ConnectionRegistry _registry;
        private readonly HashSet<MemberId> _hidden;
        private readonly IConnection? _excluded;

        public AllowedConnections(IConnectionGroupRegistry groups, ConnectionRegistry registry, MessageHiddenMembers hiddenFrom, IConnection? excluded)
        {
            _groups = groups;
            _registry = registry;
            _hidden = [.. hiddenFrom.MemberIds];
            _excluded = excluded;
        }

        public IReadOnlyCollection<IConnection> GetGroupMembers(string groupName)
        {
            List<IConnection> allowed = [];
            foreach (IConnection connection in _groups.GetGroupMembers(groupName))
            {
                if (!ReferenceEquals(connection, _excluded)
                    && _registry.TryGetPrincipal(connection.ConnectionId, out AuthenticatedPrincipal? principal)
                    && principal is not null
                    && !_hidden.Contains(principal.MemberId))
                {
                    allowed.Add(connection);
                }
            }

            return allowed;
        }

        public Task AddToGroupAsync(string groupName, IConnection connection, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task RemoveFromGroupAsync(string groupName, IConnection connection, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task RemoveFromAllGroupsAsync(IConnection connection, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
