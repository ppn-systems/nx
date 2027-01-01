// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Chat.Oversee;

namespace Nx.Socket.Chat.Abstractions;

/// <summary>
/// Read-only, server-audited oversee access to channels the signed-in member does not belong to.
/// Results are never retried on denial and must never be written to a local store.
/// </summary>
public interface IOverseeSocketClient
{
    /// <summary>Lists a keyset page of non-member channels; <paramref name="afterRoomId"/> empty requests the first page.</summary>
    Task<OverseeRoomsOutcome> ListOverseeRoomsAsync(Guid afterRoomId, int limit = 50, CancellationToken ct = default);

    /// <summary>Reads a page of one non-member channel's history strictly before <paramref name="beforeRoomSeq"/> (<c>0</c> = newest).</summary>
    Task<OverseeHistoryOutcome> ReadOverseeRoomHistoryAsync(Guid roomId, long beforeRoomSeq, int limit = 50, CancellationToken ct = default);
}
