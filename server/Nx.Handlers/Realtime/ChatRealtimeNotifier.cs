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
using Nx.Abstractions.Realtime;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Contacts.S2C;
using Nx.Contracts.Chat.Labels;
using Nx.Contracts.Chat.Labels.S2C;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Polls.S2C;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.S2C;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Handlers.Internal;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

internal sealed class ChatRealtimeNotifier : IChatRealtimeNotifier, IPollRealtimeNotifier, IAsyncDisposable
{
    private readonly IConnectionHub _hub;
    private readonly IConnectionBroadcaster _broadcaster;
    private readonly IConnectionGroupRegistry _groups;
    private readonly ConnectionRegistry _registry;
    private readonly RoomTimelineDispatch _timeline;
    private readonly RealtimeFailureLog _failures;

    public ChatRealtimeNotifier(
        IConnectionHub hub,
        IConnectionBroadcaster broadcaster,
        IConnectionGroupRegistry groups,
        ConnectionRegistry registry,
        RealtimeFailureLog? failures = null)
    {
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(broadcaster);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(registry);
        _hub = hub;
        _broadcaster = broadcaster;
        _groups = groups;
        _registry = registry;
        _timeline = new RoomTimelineDispatch(hub, broadcaster, groups, registry, failures);
        _failures = failures ?? RealtimeFailureLog.Disabled;
    }

    public Task PublishRoomMessageCreatedAsync(
        OrganizationId organizationId,
        MessageRecord message,
        ulong? excludeConnectionKey = null,
        CancellationToken ct = default)
        => this.PublishRoomMessageChangedAsync(organizationId, message, MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageCreated, excludeConnectionKey, ct);

    public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(hiddenFrom);
        return _timeline.EnqueueAsync(organizationId, message, hiddenFrom, kind, excludeConnectionKey, ct);
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime room-list push is best-effort; authoritative state lives in SyncRooms.")]
    public async Task PublishRoomListChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        RoomListChangeKind changeKind,
        long lastReadSeq = 0,
        int mentionCount = 0,
        int metadataVersion = 0,
        CancellationToken ct = default)
    {
        try
        {
            using PacketScope<RoomListChangedEvent> lease = PacketFactory<RoomListChangedEvent>.Acquire();
            RoomListChangedEvent packet = lease.Value;
            packet.RoomId = roomId.Value;
            packet.ChangeKind = changeKind;
            packet.LastReadSeq = lastReadSeq;
            packet.MentionCount = mentionCount;
            packet.MetadataVersion = metadataVersion;

            await _broadcaster
                .MulticastAsync(_groups, RealtimeGroupNames.Member(organizationId, memberId), packet, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.RoomListChanged, organizationId, ex);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort push; a client that misses it reads the members again when it opens or reloads the room.")]
    public async Task PublishRoomMembersChangedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        ulong? excludeConnectionKey = null,
        CancellationToken ct = default)
    {
        try
        {
            using PacketScope<RoomMembersChangedEvent> lease = PacketFactory<RoomMembersChangedEvent>.Acquire();
            lease.Value.RoomId = roomId.Value;

            string group = RealtimeGroupNames.Room(organizationId, roomId);
            IConnection? excluded = excludeConnectionKey is { } key ? _hub.GetConnection(key) : null;
            if (excluded is not null && !excluded.IsDisposed)
            {
                await _broadcaster.MulticastExceptAsync(_groups, group, excluded, lease.Value, true, ct).ConfigureAwait(false);
            }
            else
            {
                await _broadcaster.MulticastAsync(_groups, group, lease.Value, true, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.RoomMembersChanged, organizationId, ex);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort multi-device push; a device that misses it converges at its next SyncRoom.")]
    public async Task PublishRoomHistoryHiddenAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        ulong excludeConnectionKey,
        CancellationToken ct = default)
    {
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, memberId);
        if (connections.Count == 0)
        {
            return;
        }

        IConnection? excluded = _hub.GetConnection(excludeConnectionKey);
        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            if (connection.IsDisposed || ReferenceEquals(connection, excluded))
            {
                continue;
            }

            try
            {
                using PacketScope<RoomListChangedEvent> lease = PacketFactory<RoomListChangedEvent>.Acquire();
                lease.Value.RoomId = roomId.Value;
                lease.Value.ChangeKind = RoomListChangeKind.HistoryHidden;
                await connection.SendAsync(lease.Value, true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _failures.Report(RealtimeOperation.RoomListChanged, organizationId, ex);
            }
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort multi-device label sync; clients converge via SyncConversationLabels.")]
    public async Task PublishConversationLabelsChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<ConversationLabelRecord> labels,
        ulong? excludeConnectionKey = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labels);

        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, memberId);
        if (connections.Count == 0)
        {
            return;
        }

        IConnection? excluded = excludeConnectionKey is { } excludeId
            ? _hub.GetConnection(excludeId)
            : null;
        ConversationLabelWire[] wireLabels = ChatWireMapper.ToWireLabels(labels);
        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            if (connection.IsDisposed || ReferenceEquals(connection, excluded))
            {
                continue;
            }

            try
            {
                using PacketScope<ConversationLabelsChangedEvent> lease = PacketFactory<ConversationLabelsChangedEvent>.Acquire();
                lease.Value.Labels = wireLabels;
                await connection.SendAsync(lease.Value, true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _failures.Report(RealtimeOperation.ConversationLabelsChanged, organizationId, ex);
            }
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort contacts push; clients converge via SyncContacts.")]
    public async Task PublishContactsChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        ContactsChangeKind changeKind,
        Guid subjectId,
        CancellationToken ct = default)
    {
        try
        {
            using PacketScope<ContactsChangedEvent> lease = PacketFactory<ContactsChangedEvent>.Acquire();
            ContactsChangedEvent packet = lease.Value;
            packet.ChangeKind = changeKind;
            packet.SubjectId = subjectId;

            await _broadcaster
                .MulticastAsync(_groups, RealtimeGroupNames.Member(organizationId, memberId), packet, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.ContactsChanged, organizationId, ex);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort counts push; a client that misses it asks for its polls again.")]
    public async Task PublishPollChangedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        PollRecord poll,
        MessageHiddenMembers hiddenFrom,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(poll);
        ArgumentNullException.ThrowIfNull(hiddenFrom);
        try
        {
            using PacketScope<PollChangedEvent> lease = PacketFactory<PollChangedEvent>.Acquire();
            Fill(lease.Value, roomId, messageId, poll);
            IConnectionGroupRegistry groups = hiddenFrom.MemberIds.Count > 0
                ? new AllowedConnections(_groups, _registry, hiddenFrom, excluded: null)
                : _groups;
            await _broadcaster
                .MulticastAsync(groups, RealtimeGroupNames.Room(organizationId, roomId), lease.Value, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.RoomTimeline, organizationId, ex);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort multi-device push; a device that misses it asks for its polls again.")]
    public async Task PublishOwnPollVoteAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        MessageId messageId,
        PollRecord poll,
        ulong excludeConnectionKey,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(poll);
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, memberId);
        if (connections.Count == 0)
        {
            return;
        }

        IConnection? excluded = _hub.GetConnection(excludeConnectionKey);
        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            if (connection.IsDisposed || ReferenceEquals(connection, excluded))
            {
                continue;
            }

            try
            {
                using PacketScope<PollChangedEvent> lease = PacketFactory<PollChangedEvent>.Acquire();
                Fill(lease.Value, roomId, messageId, poll);
                await connection.SendAsync(lease.Value, true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _failures.Report(RealtimeOperation.RoomTimeline, organizationId, ex);
            }
        }
    }

    private static void Fill(PollChangedEvent packet, RoomId roomId, MessageId messageId, PollRecord poll)
    {
        packet.RoomId = roomId.Value;
        packet.MessageId = messageId.Value;
        packet.Polls = [ChatWireMapper.ToWirePoll(poll)];
    }

    public ValueTask DisposeAsync() => _timeline.DisposeAsync();
}
