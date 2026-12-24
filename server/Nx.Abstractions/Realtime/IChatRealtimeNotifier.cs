// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Realtime;

/// <summary>
/// Segregated realtime port publishing committed message events and room-list/read-state changes.
/// </summary>
public interface IChatRealtimeNotifier
{
    /// <summary>
    /// Enqueues a newly created message on the room's single-writer queue for ordered fan-out. Every member of the room may see a new
    /// message; a change to an existing one goes through <see cref="PublishRoomMessageChangedAsync"/>.
    /// </summary>
    Task PublishRoomMessageCreatedAsync(
        OrganizationId organizationId,
        MessageRecord message,
        ulong? excludeConnectionKey = null,
        CancellationToken ct = default);

    /// <summary>
    /// Enqueues a committed change to an existing message (edit, recall, and later reactions or mentions) as a full snapshot carrying
    /// its new <c>ModSeq</c>, on the same single-writer room queue as creations. Callers publish strictly after the commit.
    /// No connection of a member named in <paramref name="hiddenFrom"/> receives it.
    /// </summary>
    Task PublishRoomMessageChangedAsync(
        OrganizationId organizationId,
        MessageRecord message,
        MessageHiddenMembers hiddenFrom,
        RoomTimelineEventKind kind,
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
    /// Tells the room's group, once, that who is in <paramref name="roomId"/> or a role in it changed. The connection that
    /// made the change (<paramref name="excludeConnectionKey"/>) is left out: its own command reads the room again. Call it
    /// after the commit, once the members who left are out of the group.
    /// </summary>
    Task PublishRoomMembersChangedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        ulong? excludeConnectionKey = null,
        CancellationToken ct = default);

    /// <summary>
    /// Tells the member's other connections that messages left their view of <paramref name="roomId"/>
    /// (<see cref="RoomListChangeKind.HistoryHidden"/>). The connection that did it has applied it already.
    /// </summary>
    Task PublishRoomHistoryHiddenAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        ulong excludeConnectionKey,
        CancellationToken ct = default)
        => this.PublishRoomListChangedAsync(organizationId, memberId, roomId, RoomListChangeKind.HistoryHidden, ct: ct);

    /// <summary>
    /// Pushes updated personal conversation labels to all live connections of <paramref name="memberId"/> in <paramref name="organizationId"/>.
    /// </summary>
    Task PublishConversationLabelsChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<ConversationLabelRecord> labels,
        ulong? excludeConnectionKey = null,
        CancellationToken ct = default);

    /// <summary>
    /// Pushes a contact, friend-request, group-invitation, or privacy change notification to all live connections
    /// of <paramref name="memberId"/> in <paramref name="organizationId"/>.
    /// </summary>
    Task PublishContactsChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        ContactsChangeKind changeKind,
        System.Guid subjectId,
        CancellationToken ct = default);
}
