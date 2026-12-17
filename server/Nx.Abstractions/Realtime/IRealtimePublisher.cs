// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat;
using Nx.Contracts.Identity;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Realtime;

/// <summary>
/// Transport-agnostic realtime fan-out and session disconnect seam implemented by <c>Nx.Handlers</c>.
/// </summary>
public interface IRealtimePublisher
{
    /// <summary>
    /// Joins an authenticated connection to its organization and member realtime groups.
    /// </summary>
    Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>
    /// Joins an authenticated connection to its room timeline groups (<c>r:{organizationId:N}:{roomId:N}</c>).
    /// </summary>
    Task JoinRoomGroupsAsync(
        ulong connectionKey,
        OrganizationId organizationId,
        IReadOnlyList<RoomId> roomIds,
        CancellationToken ct = default);

    /// <summary>
    /// Adds all active connections of <paramref name="memberId"/> in <paramref name="organizationId"/> to the room group.
    /// </summary>
    Task AddMemberToRoomGroupAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>
    /// Removes all active connections of <paramref name="memberId"/> in <paramref name="organizationId"/> from the room group.
    /// </summary>
    Task RemoveMemberFromRoomGroupAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>
    /// Enqueues a committed message timeline event on the room's single-writer queue for ordered fan-out.
    /// </summary>
    Task PublishRoomMessageCreatedAsync(
        OrganizationId organizationId,
        MessageRecord message,
        ulong? excludeConnectionKey = null,
        CancellationToken ct = default);

    /// <summary>
    /// Pushes a room-list or read-state change to all live connections of <paramref name="memberId"/> in <paramref name="organizationId"/>.
    /// </summary>
    Task PublishRoomListChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        RoomListChangeKind changeKind,
        long lastReadSeq = 0,
        int mentionCount = 0,
        int metadataVersion = 0,
        CancellationToken ct = default);

    /// <summary>
    /// Notifies and disconnects live connections bound to <paramref name="sessionId"/>.
    /// </summary>
    Task DisconnectDeviceSessionAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId sessionId,
        SessionRevokeReason reason,
        CancellationToken ct = default);

    /// <summary>
    /// Notifies and disconnects all live connections belonging to <paramref name="memberId"/>.
    /// </summary>
    Task DisconnectMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        SessionRevokeReason reason,
        CancellationToken ct = default);

    /// <summary>
    /// Notifies and disconnects all live connections belonging to <paramref name="organizationId"/>.
    /// </summary>
    Task DisconnectOrganizationAsync(
        OrganizationId organizationId,
        SessionRevokeReason reason,
        CancellationToken ct = default);

    /// <summary>
    /// Updates live connections for <paramref name="memberId"/> with newly compiled RBAC permissions and pushes <c>MemberPermissionsChanged</c>.
    /// </summary>
    Task NotifyMemberPermissionsChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        EffectivePermissionSet permissions,
        int permissionEpoch,
        CancellationToken ct = default);
}
