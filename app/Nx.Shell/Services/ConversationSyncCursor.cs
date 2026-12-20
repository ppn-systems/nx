// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services;

/// <summary>Pure rule for where a conversation delta sync starts, how the cursor moves and when paging continues.</summary>
internal static class ConversationSyncCursor
{
    /// <summary>Returns the highest cached sequence, or the tail window start of the room when nothing is cached.</summary>
    internal static long Start(IReadOnlyList<ChatMessageItem> cached, long roomLastSeq, int pageLimit)
    {
        if (cached.Count == 0)
        {
            return Math.Max(0, roomLastSeq - pageLimit);
        }

        long maxSeq = 0;
        for (int i = 0; i < cached.Count; i++)
        {
            if (cached[i].RoomSeq > maxSeq)
            {
                maxSeq = cached[i].RoomSeq;
            }
        }

        return maxSeq;
    }

    /// <summary>Returns the larger of the cursor and the sequence; the cursor never moves backwards.</summary>
    internal static long Advance(long cursor, long roomSeq) => roomSeq > cursor ? roomSeq : cursor;

    /// <summary>Whether another page should be requested after receiving <paramref name="receivedCount"/> messages.</summary>
    internal static bool HasNextPage(bool hasMore, int receivedCount) => hasMore && receivedCount > 0;
}
