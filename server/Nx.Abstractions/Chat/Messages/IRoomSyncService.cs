// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Messages;

/// <summary>
/// Segregated application service serving room summaries, delta timeline sync, and keyset history pagination.
/// </summary>
public interface IRoomSyncService
{
    /// <summary>Joins room groups and returns authoritative room summaries for the caller.</summary>
    Task<SyncRoomsResult> SyncRoomsAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Returns state-based delta messages (<c>mod_seq &gt; sinceModSeq</c>) for a room.</summary>
    Task<SyncRoomResult> SyncRoomAsync(
        RequestContext context,
        RoomId roomId,
        long sinceModSeq,
        int limit,
        long lowestHeldSeq = 0,
        CancellationToken ct = default);

    /// <summary>Returns an older keyset page of messages before <paramref name="beforeRoomSeq"/>.</summary>
    Task<GetRoomHistoryResult> GetRoomHistoryAsync(
        RequestContext context,
        RoomId roomId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Returns the page that holds <paramref name="messageId"/>, read below a bound a little above it. A message the
    /// caller cannot read in that room gives no rows and bound 0, whatever the reason.
    /// </summary>
    Task<GetRoomHistoryResult> GetRoomHistoryAroundAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        int limit,
        CancellationToken ct = default);
}
