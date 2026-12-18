// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Codec.Pooling;
using Nalix.Runtime.Extensions;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.S2C;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.S2C;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Handlers.Internal;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

internal sealed class RealtimePublisher : IRealtimePublisher, IOmnichannelRealtimeNotifier, IAsyncDisposable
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

        if (_registry.TryGetPrincipal(connection.ConnectionId, out AuthenticatedPrincipal? principal)
            && principal is not null
            && principal.Permissions.HasPermission(Permissions.OmnichannelConversationRead))
        {
            await _groups.AddToGroupAsync(FormatOmnichannelGroup(organizationId), connection, ct).ConfigureAwait(false);
        }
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
            packet.ChangeKind = changeKind;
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
                // Best-effort label sync push.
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
                .MulticastAsync(_groups, FormatMemberGroup(organizationId, memberId), packet, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Best-effort realtime notification; clients converge via SyncContacts.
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
                if (permissions.HasPermission(Permissions.OmnichannelConversationRead))
                {
                    await _groups.AddToGroupAsync(FormatOmnichannelGroup(organizationId), connection, ct).ConfigureAwait(false);
                }
                else
                {
                    await _groups.RemoveFromGroupAsync(FormatOmnichannelGroup(organizationId), connection, ct).ConfigureAwait(false);
                }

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

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via SyncOmniConversations/SyncOmniConversation.")]
    public async Task PublishOmniMessageAsync(
        OrganizationId organizationId,
        OmniMessageRecord message,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        try
        {
            using PacketScope<OmniMessageEvent> lease = PacketFactory<OmniMessageEvent>.Acquire();
            lease.Value.Message = OmnichannelWireMapper.ToWire(message);
            await _broadcaster
                .MulticastAsync(_groups, FormatOmnichannelGroup(organizationId), lease.Value, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Best-effort realtime notification.
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via SyncOmniConversations.")]
    public async Task PublishOmniConversationChangedAsync(
        OrganizationId organizationId,
        OmniConversationSummary conversation,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);

        try
        {
            using PacketScope<OmniConversationChangedEvent> lease = PacketFactory<OmniConversationChangedEvent>.Acquire();
            lease.Value.Conversation = OmnichannelWireMapper.ToGroupEventWire(conversation);
            await _broadcaster
                .MulticastAsync(_groups, FormatOmnichannelGroup(organizationId), lease.Value, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Best-effort realtime notification.
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via ListChannelAccounts.")]
    public async Task PublishChannelAccountStatusChangedAsync(
        OrganizationId organizationId,
        ChannelAccountRecord account,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(account);

        try
        {
            using PacketScope<ChannelAccountStatusChangedEvent> lease = PacketFactory<ChannelAccountStatusChangedEvent>.Acquire();
            lease.Value.Account = OmnichannelWireMapper.ToWire(account);
            await _broadcaster
                .MulticastAsync(_groups, FormatOmnichannelGroup(organizationId), lease.Value, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Best-effort realtime notification.
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort QR progress push; the requester can restart the login.")]
    public async Task PublishZaloQrLoginUpdatedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        ZaloQrLoginUpdate update,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        // QR images are credentials-in-waiting: deliver only to the requesting member's own connections.
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, requestedByMemberId);
        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            if (connection.IsDisposed)
            {
                continue;
            }

            try
            {
                using PacketScope<ZaloQrLoginUpdatedEvent> lease = PacketFactory<ZaloQrLoginUpdatedEvent>.Acquire();
                ZaloQrLoginUpdatedEvent packet = lease.Value;
                packet.LoginId = update.LoginId;
                packet.Status = OmnichannelWireMapper.ToWireQrStatus(update.Progress);
                packet.QrImagePngBase64 = update.QrImagePngBase64 ?? string.Empty;
                packet.ExpiresAtUnixMs = update.ExpiresAtUnixMs;
                packet.ChannelAccountId = update.ChannelAccountId;
                packet.DisplayName = update.DisplayName ?? string.Empty;
                await connection.SendAsync(packet, true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Best-effort push to one connection.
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
            packet.Kind = RoomTimelineEventKind.MessageCreated;
            packet.Message = ChatWireMapper.ToWireMessage(message);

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
                lease.Value.Reason = reason;
                await connection.SendAsync(lease.Value, true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Best-effort notification before disconnect.
            }

            connection.Disconnect("session revoked");
        }
    }

    private static string FormatOrganizationGroup(OrganizationId organizationId)
        => string.Concat("o:", organizationId.Value.ToString("N"));

    private static string FormatOmnichannelGroup(OrganizationId organizationId)
        => string.Concat("omni:", organizationId.Value.ToString("N"));

    private static string FormatMemberGroup(OrganizationId organizationId, MemberId memberId)
        => string.Concat("m:", organizationId.Value.ToString("N"), ":", memberId.Value.ToString("N"));

    private static string FormatRoomGroup(OrganizationId organizationId, RoomId roomId)
        => string.Concat("r:", organizationId.Value.ToString("N"), ":", roomId.Value.ToString("N"));
}
