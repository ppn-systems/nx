// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Board;

/// <summary>
/// Segregated persistence port for room board notes and reminders.
/// </summary>
public interface IRoomBoardStore
{
    /// <summary>Lists board notes and reminders for <paramref name="roomId"/>.</summary>
    Task<IReadOnlyList<RoomBoardItemRecord>> ListRoomBoardItemsAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>Returns the item of <paramref name="roomId"/>, or <see langword="null"/> when the room holds none under this id.</summary>
    Task<RoomBoardItemRecord?> GetRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomId roomId,
        BoardItemId itemId,
        CancellationToken ct = default);

    /// <summary>
    /// Stores a new board note or reminder in <see cref="RoomBoardItemRecord.RoomId"/>. Nothing is stored, and the item is
    /// <see langword="null"/>, when the room already holds <see cref="ChatDomainPolicy.MaxBoardItemsPerRoom"/> items
    /// (<c>BoardFull</c>) or the id is in use. Creations that run at the same moment may pass the limit by the writes in flight.
    /// </summary>
    Task<(RoomBoardItemRecord? Item, bool BoardFull)> CreateRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomBoardItemRecord item,
        CancellationToken ct = default);

    /// <summary>
    /// Changes an item of <see cref="RoomBoardItemRecord.RoomId"/>, however many the room holds; the author and the creation
    /// time stay, and the reply names the stored author. <see langword="null"/> when the room holds no such item: an update
    /// never stores one again. With <paramref name="keepDueAt"/> the stored due time stays; otherwise it is replaced, and
    /// a time that differs from the stored one lets a fired reminder fire again.
    /// </summary>
    Task<RoomBoardItemRecord?> UpdateRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomBoardItemRecord item,
        bool keepDueAt,
        CancellationToken ct = default);

    /// <summary>
    /// Reads up to <paramref name="limit"/> reminders that are due at <paramref name="now"/> and have not fired, oldest
    /// due time first and then by id, starting after <paramref name="after"/>.
    /// </summary>
    Task<IReadOnlyList<DueReminder>> ListDueRemindersAsync(
        OrganizationId organizationId,
        DateTimeOffset now,
        DueReminder? after,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Fires one reminder in one transaction, under the room row lock: it is marked fired only while it is still unfired and
    /// due, so a change or delete that committed first wins and it fires once. Unless it is too late or the room is closed or
    /// archived, the timeline gets a <c>reminder.due</c> line and each member to alert a push row with its sequence.
    /// </summary>
    /// <returns>The line to publish, or <see langword="null"/> when there is none.</returns>
    Task<MessageRecord?> FireReminderAsync(
        OrganizationId organizationId,
        DueReminder reminder,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>Deletes a board note or reminder from <paramref name="roomId"/>.</summary>
    Task<bool> DeleteRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomId roomId,
        BoardItemId itemId,
        CancellationToken ct = default);
}
