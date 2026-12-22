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

    /// <summary>Creates or updates a board note or reminder in <see cref="RoomBoardItemRecord.RoomId"/>.</summary>
    Task<RoomBoardItemRecord?> UpsertRoomBoardItemAsync(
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
