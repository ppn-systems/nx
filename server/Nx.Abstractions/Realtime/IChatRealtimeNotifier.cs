// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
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
    /// Enqueues a committed message timeline event on the room's single-writer queue for ordered fan-out.
    /// </summary>
    Task PublishRoomMessageCreatedAsync(
        OrganizationId organizationId,
        MessageRecord message,
        ulong? excludeConnectionKey = null,
        CancellationToken ct = default);

    /// <summary>
    /// Enqueues a committed change to an existing message (edit, recall, and later reactions or mentions) as a full snapshot carrying
    /// its new <c>ModSeq</c>, on the same single-writer room queue as creations. Callers publish strictly after the commit.
    /// </summary>
    Task PublishRoomMessageChangedAsync(
        OrganizationId organizationId,
        MessageRecord message,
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
