// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Shell.Services.Conversations;

/// <summary>Pure rule for where a conversation delta sync starts, how the cursor moves and when paging continues.</summary>
internal static class ConversationSyncCursor
{
    /// <summary>
    /// Returns the highest cached sequence, or the tail window start of the room when nothing sequenced is cached.
    /// A highest value of zero or below (no rows, own unsequenced sends, or only prepended older history) counts as nothing sequenced.
    /// </summary>
    internal static long Start(long? highestCachedSeq, long roomLastSeq, int pageLimit)
    {
        return highestCachedSeq is null or <= 0
            ? Math.Max(0, roomLastSeq - pageLimit)
            : highestCachedSeq.Value;
    }

    /// <summary>Returns the larger of the cursor and the sequence; the cursor never moves backwards.</summary>
    internal static long Advance(long cursor, long roomSeq) => roomSeq > cursor ? roomSeq : cursor;

    /// <summary>Whether another page should be requested after receiving <paramref name="receivedCount"/> messages.</summary>
    internal static bool HasNextPage(bool hasMore, int receivedCount) => hasMore && receivedCount > 0;
}
