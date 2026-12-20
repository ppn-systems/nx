// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Shell.Services;

/// <summary>Pure rule for where a conversation delta sync starts, how the cursor moves and when paging continues.</summary>
internal static class ConversationSyncCursor
{
    /// <summary>Returns the highest cached sequence, or the tail window start of the room when nothing is cached.</summary>
    internal static long Start(long? highestCachedSeq, long roomLastSeq, int pageLimit)
    {
        return highestCachedSeq is null
            ? Math.Max(0, roomLastSeq - pageLimit)
            : Math.Max(0, highestCachedSeq.Value);
    }

    /// <summary>Returns the larger of the cursor and the sequence; the cursor never moves backwards.</summary>
    internal static long Advance(long cursor, long roomSeq) => roomSeq > cursor ? roomSeq : cursor;

    /// <summary>Whether another page should be requested after receiving <paramref name="receivedCount"/> messages.</summary>
    internal static bool HasNextPage(bool hasMore, int receivedCount) => hasMore && receivedCount > 0;
}
