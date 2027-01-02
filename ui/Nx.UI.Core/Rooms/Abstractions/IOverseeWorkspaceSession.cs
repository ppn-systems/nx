// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;

namespace Nx.UI.Core.Rooms.Abstractions;

/// <summary>
/// The read-only oversee mode: non-member channels, audited by the server on every call, held in memory only.
/// </summary>
public interface IOverseeWorkspaceSession
{
    /// <summary>Lists non-member channels reviewable in read-only oversee mode (every call is audited server-side).</summary>
    Task<(OpStatus Status, bool HasMore, IReadOnlyList<ConversationRoomItem> Rooms)> ListRoomsAsync(
        Guid afterRoomId,
        int limit = 50,
        CancellationToken ct = default);

    /// <summary>
    /// Reads a page of a non-member channel's history strictly before <paramref name="beforeRoomSeq"/> (<c>0</c> = newest).
    /// Results are memory-only and never reach the local store.
    /// </summary>
    Task<(OpStatus Status, bool HasMore, IReadOnlyList<ChatMessageItem> Messages)> ReadHistoryAsync(
        Guid roomId,
        long beforeRoomSeq,
        int limit = 50,
        CancellationToken ct = default);

    /// <summary>Takes the overseen rooms and their messages out of memory; answers still out are dropped.</summary>
    void Close();
}
