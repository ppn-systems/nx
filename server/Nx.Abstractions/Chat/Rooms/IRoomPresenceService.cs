// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Rooms;

/// <summary>
/// Segregated service for ephemeral typing signals and other members' read positions.
/// </summary>
public interface IRoomPresenceService
{
    /// <summary>Announces that the caller started or stopped typing; ephemeral, never persisted.</summary>
    Task<OpStatus> SetTypingAsync(
        RequestContext context,
        RoomId roomId,
        bool isTyping,
        ulong? sourceConnectionKey,
        CancellationToken ct = default);

    /// <summary>Loads the other members' read positions (aggregate without identities in large rooms).</summary>
    Task<(OpStatus Status, RoomReadStates States)> GetRoomReadStatesAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default);
}

/// <summary>Other members' read positions for one room.</summary>
/// <param name="ReceiptsEnabled"><see langword="false"/> when the organization disabled receipts; arrays are then empty.</param>
/// <param name="IsAggregate"><see langword="true"/> for large rooms; <paramref name="MemberIds"/> is then empty.</param>
/// <param name="MemberIds">Other members, parallel to <paramref name="ReadSeqs"/>.</param>
/// <param name="ReadSeqs">Other members' last read room sequences.</param>
public readonly record struct RoomReadStates(
    bool ReceiptsEnabled,
    bool IsAggregate,
    IReadOnlyList<MemberId> MemberIds,
    IReadOnlyList<long> ReadSeqs);
