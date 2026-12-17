// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Codec.Pooling;
using Nalix.Runtime.Extensions;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.S2C;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.S2C;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

internal sealed class RealtimePublisher : IRealtimePublisher, IAsyncDisposable
{
    private readonly IConnectionHub _hub;
    private readonly IConnectionBroadcaster _broadcaster;
    private readonly IConnectionGroupRegistry _groups;
    private readonly ConnectionRegistry _registry;
    private readonly ConcurrentDictionary<(OrganizationId OrganizationId, RoomId RoomId), RoomSerialDispatcher> _roomDispatchers = new();

    public RealtimePublisher(
        IConnectionHub hub,
        IConnectionBroadcaster broadcaster,
        IConnectionGroupRegistry groups,
        ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(broadcaster);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(registry);
        _hub = hub;
        _broadcaster = broadcaster;
        _groups = groups;
        _registry = registry;
    }

    public async Task JoinAuthenticatedGroupsAsync(
        ulong connectionKey,
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        IConnection? connection = _hub.GetConnection(connectionKey);
        if (connection is null || connection.IsDisposed)
        {
            return;
        }

        await _groups.MapToUserAsync(memberId.Value.ToString("N"), connection, ct).ConfigureAwait(false);
        await _groups.AddToGroupAsync(FormatOrganizationGroup(organizationId), connection, ct).ConfigureAwait(false);
        await _groups.AddToGroupAsync(FormatMemberGroup(organizationId, memberId), connection, ct).ConfigureAwait(false);
    }

    public async Task JoinRoomGroupsAsync(
        ulong connectionKey,
        OrganizationId organizationId,
        IReadOnlyList<RoomId> roomIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roomIds);

        IConnection? connection = _hub.GetConnection(connectionKey);
        if (connection is null || connection.IsDisposed)
        {
            return;
        }

        for (int i = 0; i < roomIds.Count; i++)
        {
            if (connection.IsDisposed)
            {
                break;
            }

            await _groups.AddToGroupAsync(FormatRoomGroup(organizationId, roomIds[i]), connection, ct).ConfigureAwait(false);
        }
    }

    public async Task AddMemberToRoomGroupAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, memberId);
        string groupName = FormatRoomGroup(organizationId, roomId);

        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            if (!connection.IsDisposed)
            {
                await _groups.AddToGroupAsync(groupName, connection, ct).ConfigureAwait(false);
            }
        }
    }

    public async Task RemoveMemberFromRoomGroupAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, memberId);
        string groupName = FormatRoomGroup(organizationId, roomId);

        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            if (!connection.IsDisposed)
            {
                await _groups.RemoveFromGroupAsync(groupName, connection, ct).ConfigureAwait(false);
            }
        }
    }

    public Task PublishRoomMessageCreatedAsync(
        OrganizationId organizationId,
        MessageRecord message,
        ulong? excludeConnectionKey = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        RoomSerialDispatcher dispatcher = _roomDispatchers.GetOrAdd(
            (organizationId, message.RoomId),
            _ => new RoomSerialDispatcher(this.DispatchRoomTimelineAsync));

        return dispatcher.EnqueueAsync(organizationId, message, excludeConnectionKey, ct);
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
            packet.ChangeKind = MapRoomListChangeKind(changeKind);
            packet.LastReadSeq = lastReadSeq;
            packet.MentionCount = mentionCount;
            packet.MetadataVersion = metadataVersion;

            await _broadcaster
                .MulticastAsync(_groups, FormatMemberGroup(organizationId, memberId), packet, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Best-effort realtime notification; clients converge via SyncRooms.
        }
    }

    public Task DisconnectDeviceSessionAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId sessionId,
        SessionRevokeReason reason,
        CancellationToken ct = default)
    {
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByDeviceSession(organizationId, memberId, sessionId);
        return this.NotifyAndDisconnectAsync(connections, sessionId, reason, ct);
    }

    public Task DisconnectMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        SessionRevokeReason reason,
        CancellationToken ct = default)
    {
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, memberId);
        return this.NotifyAndDisconnectAsync(connections, DeviceSessionId.Empty, reason, ct);
    }

    public Task DisconnectOrganizationAsync(
        OrganizationId organizationId,
        SessionRevokeReason reason,
        CancellationToken ct = default)
    {
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByOrganization(organizationId);
        return this.NotifyAndDisconnectAsync(connections, DeviceSessionId.Empty, reason, ct);
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort live permission push; connection principal and level are already updated.")]
    public async Task NotifyMemberPermissionsChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        EffectivePermissionSet permissions,
        int permissionEpoch,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(permissions);

        _registry.UpdateMemberPermissions(organizationId, memberId, permissions);
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, memberId);
        string[] roleSlugs = [.. permissions.RoleSlugs];
        string[] effectivePermissions = [.. permissions.FlattenedPermissions];

        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            if (connection.IsDisposed)
            {
                continue;
            }

            try
            {
                using PacketScope<MemberPermissionsChanged> lease = PacketFactory<MemberPermissionsChanged>.Acquire();
                lease.Value.RoleSlugs = roleSlugs;
                lease.Value.EffectivePermissions = effectivePermissions;
                lease.Value.PermissionEpoch = permissionEpoch;
                await connection.SendAsync(lease.Value, true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Best-effort permission push.
            }
        }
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
            packet.Kind = RoomTimelineEventKindWire.MessageCreated;
            packet.Message = ToWireMessage(message);

            string groupName = FormatRoomGroup(item.OrganizationId, message.RoomId);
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
            // Best-effort realtime delivery; client state machine heals any missed sequence via SyncRoom.
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort push notification before forcing connection disconnect.")]
    private async Task NotifyAndDisconnectAsync(
        IReadOnlyList<IConnection> connections,
        DeviceSessionId sessionId,
        SessionRevokeReason reason,
        CancellationToken ct)
    {
        SessionRevokeReasonWire wireReason = MapRevokeReason(reason);

        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            if (connection.IsDisposed)
            {
                continue;
            }

            _registry.ClearPrincipal(connection.ConnectionId);

            try
            {
                using PacketScope<SessionRevoked> lease = PacketFactory<SessionRevoked>.Acquire();
                lease.Value.DeviceSessionId = sessionId.Value;
                lease.Value.Reason = wireReason;
                await connection.SendAsync(lease.Value, true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Best-effort notification before disconnect.
            }

            connection.Disconnect("session revoked");
        }
    }

    private static MessageWire ToWireMessage(MessageRecord record)
    {
        Guid[] mentions = record.MentionIds.Count == 0 ? [] : new Guid[record.MentionIds.Count];
        for (int i = 0; i < record.MentionIds.Count; i++)
        {
            mentions[i] = record.MentionIds[i].Value;
        }

        return new MessageWire
        {
            MessageId = record.Id.Value,
            RoomId = record.RoomId.Value,
            RoomSeq = record.RoomSeq,
            ModSeq = record.ModSeq,
            SenderId = record.SenderId.Value,
            ClientMessageId = record.ClientMessageId ?? Guid.Empty,
            Kind = record.Kind == MessageKind.System ? MessageKindWire.System : MessageKindWire.User,
            ReplyToMessageId = record.ReplyToMessageId?.Value ?? Guid.Empty,
            Body = record.RecalledAt is not null ? string.Empty : (record.Body ?? string.Empty),
            MentionIds = mentions,
            MentionAll = record.MentionAll,
            CreatedAtUnixMs = record.CreatedAt.ToUnixTimeMilliseconds(),
            EditedAtUnixMs = record.EditedAt?.ToUnixTimeMilliseconds() ?? 0L,
            IsRecalled = record.RecalledAt is not null,
        };
    }

    private static string FormatOrganizationGroup(OrganizationId organizationId)
        => string.Concat("o:", organizationId.Value.ToString("N"));

    private static string FormatMemberGroup(OrganizationId organizationId, MemberId memberId)
        => string.Concat("m:", organizationId.Value.ToString("N"), ":", memberId.Value.ToString("N"));

    private static string FormatRoomGroup(OrganizationId organizationId, RoomId roomId)
        => string.Concat("r:", organizationId.Value.ToString("N"), ":", roomId.Value.ToString("N"));

    private static RoomListChangeKindWire MapRoomListChangeKind(RoomListChangeKind kind)
        => kind switch
        {
            RoomListChangeKind.Joined => RoomListChangeKindWire.Joined,
            RoomListChangeKind.Left => RoomListChangeKindWire.Left,
            RoomListChangeKind.ReadStateUpdated => RoomListChangeKindWire.ReadStateUpdated,
            RoomListChangeKind.MetadataUpdated => RoomListChangeKindWire.MetadataUpdated,
            _ => RoomListChangeKindWire.MetadataUpdated,
        };

    private static SessionRevokeReasonWire MapRevokeReason(SessionRevokeReason reason)
        => reason switch
        {
            SessionRevokeReason.UserSignOut => SessionRevokeReasonWire.UserSignOut,
            SessionRevokeReason.AdminRevoked => SessionRevokeReasonWire.AdminRevoked,
            SessionRevokeReason.AccountDisabled => SessionRevokeReasonWire.AccountDisabled,
            SessionRevokeReason.OrganizationSuspended => SessionRevokeReasonWire.OrganizationSuspended,
            SessionRevokeReason.TokenReuseDetected => SessionRevokeReasonWire.TokenReuseDetected,
            SessionRevokeReason.RoleChanged => SessionRevokeReasonWire.RoleChanged,
            _ => SessionRevokeReasonWire.AdminRevoked,
        };

    private sealed record RoomTimelineWorkItem(
        OrganizationId OrganizationId,
        MessageRecord Message,
        ulong? ExcludeConnectionKey,
        TaskCompletionSource Completion);

    private sealed class RoomSerialDispatcher : IAsyncDisposable
    {
        private readonly Channel<RoomTimelineWorkItem> _channel;
        private readonly Func<RoomTimelineWorkItem, Task> _worker;
        private readonly Task _pumpTask;

        public RoomSerialDispatcher(Func<RoomTimelineWorkItem, Task> worker)
        {
            _worker = worker;
            _channel = Channel.CreateUnbounded<RoomTimelineWorkItem>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false,
            });
            _pumpTask = Task.Run(this.PumpAsync);
        }

        public Task EnqueueAsync(
            OrganizationId organizationId,
            MessageRecord message,
            ulong? excludeConnectionKey,
            CancellationToken ct)
        {
            TaskCompletionSource tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            RoomTimelineWorkItem item = new(organizationId, message, excludeConnectionKey, tcs);

            if (!_channel.Writer.TryWrite(item))
            {
                _ = tcs.TrySetCanceled(ct);
                return tcs.Task;
            }

            return ct.CanBeCanceled ? tcs.Task.WaitAsync(ct) : tcs.Task;
        }

        public async ValueTask DisposeAsync()
        {
            _ = _channel.Writer.TryComplete();
            await _pumpTask.ConfigureAwait(false);
        }

        private async Task PumpAsync()
        {
            await foreach (RoomTimelineWorkItem item in _channel.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
            {
                try
                {
                    await _worker(item).ConfigureAwait(false);
                    _ = item.Completion.TrySetResult();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _ = item.Completion.TrySetException(ex);
                }
            }
        }
    }
}
