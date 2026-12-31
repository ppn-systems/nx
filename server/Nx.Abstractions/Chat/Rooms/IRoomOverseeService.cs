// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Rooms;

/// <summary>
/// Read-only, audited oversee access to channels the caller is not a member of.
/// Never joins the caller to a room, never writes read state and never publishes realtime events.
/// </summary>
public interface IRoomOverseeService
{
    /// <summary>Lists a keyset page of non-member channels (audited).</summary>
    Task<OverseeRoomsResult> ListOverseeRoomsAsync(
        RequestContext context,
        RoomId afterRoomId,
        int limit,
        CancellationToken ct = default);

    /// <summary>Reads a page of older messages of a non-member channel (audited).</summary>
    Task<OverseeHistoryResult> ReadOverseeRoomHistoryAsync(
        RequestContext context,
        RoomId roomId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct = default);
}
