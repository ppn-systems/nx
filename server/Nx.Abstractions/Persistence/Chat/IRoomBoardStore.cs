// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat;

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

    /// <summary>
    /// Creates or updates a board note or reminder in <see cref="RoomBoardItemRecord.RoomId"/>. Nothing is stored, and
    /// the item is <see langword="null"/>, when the id belongs to another room, or when the id is new and the room already
    /// holds <see cref="ChatDomainPolicy.MaxBoardItemsPerRoom"/> items (<c>BoardFull</c>). An existing item is updated
    /// however many the room holds. Creations that run at the same moment may pass the limit by the writes in flight.
    /// </summary>
    Task<(RoomBoardItemRecord? Item, bool BoardFull)> UpsertRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomBoardItemRecord item,
        CancellationToken ct = default);

    /// <summary>Deletes a board note or reminder from <paramref name="roomId"/>.</summary>
    Task<bool> DeleteRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomId roomId,
        BoardItemId itemId,
        CancellationToken ct = default);
}
