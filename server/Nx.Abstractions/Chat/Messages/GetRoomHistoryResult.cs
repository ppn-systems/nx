// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Messages;

namespace Nx.Abstractions.Chat.Messages;

/// <summary>
/// Outcome of <see cref="IRoomSyncService.GetRoomHistoryAsync"/>.
/// </summary>
public sealed record GetRoomHistoryResult
{
    /// <summary>Operation status.</summary>
    public required OpStatus Status { get; init; }

    /// <summary>Whether older messages exist before the earliest returned item.</summary>
    public bool HasMore { get; init; }

    /// <summary>Returned messages ordered by ascending <see cref="MessageRecord.RoomSeq"/>.</summary>
    public IReadOnlyList<MessageRecord> Messages { get; init; } = [];

    /// <summary>Exclusive upper bound the page was read below; 0 when there is no page.</summary>
    public long BeforeRoomSeq { get; init; }
}
