// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Rooms;

namespace Nx.UI.Core.Messages.Abstractions;

/// <summary>
/// Segregated workspace session port for searching messages and reading pages of an internal room's history.
/// </summary>
public interface IMessageSearchWorkspaceSession
{
    /// <summary>
    /// Searches messages inside a room, or every room the caller belongs to when <paramref name="roomId"/> is <see cref="Guid.Empty"/>.
    /// Results are newest first; <paramref name="before"/> continues after the last row of the previous page.
    /// A refusal, a fault and a missing answer are the page's status; only <paramref name="ct"/> throws.
    /// </summary>
    Task<MessageSearchPage> SearchRoomMessagesAsync(
        Guid roomId,
        string query,
        Guid? senderMemberId = null,
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtc = null,
        int limit = 30,
        MessageSearchCursor? before = null,
        CancellationToken ct = default);

    /// <summary>
    /// Loads up to <paramref name="limit"/> messages of an internal room with a room sequence below
    /// <paramref name="beforeRoomSeq"/>. Nothing of it is written to the local store.
    /// </summary>
    Task<RoomHistoryPage> LoadRoomHistoryAsync(Guid roomId, long beforeRoomSeq, int limit, CancellationToken ct = default);

    /// <summary>
    /// Loads up to <paramref name="limit"/> messages of an internal room around <paramref name="messageId"/>, with the
    /// sequence they were read below. Nothing of it is written to the local store.
    /// </summary>
    Task<RoomHistoryPage> LoadRoomHistoryAroundAsync(Guid roomId, Guid messageId, int limit, CancellationToken ct = default);
}
