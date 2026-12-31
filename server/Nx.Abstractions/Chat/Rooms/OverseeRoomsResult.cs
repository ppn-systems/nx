// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Rooms;

namespace Nx.Abstractions.Chat.Rooms;

/// <summary>
/// Outcome of <see cref="IRoomOverseeService.ListOverseeRoomsAsync"/>.
/// </summary>
public sealed record OverseeRoomsResult
{
    /// <summary>Operation status.</summary>
    public required OpStatus Status { get; init; }

    /// <summary>Whether more rooms exist after the last returned item.</summary>
    public bool HasMore { get; init; }

    /// <summary>Reviewable rooms ordered by room identifier.</summary>
    public IReadOnlyList<OverseeRoomRecord> Rooms { get; init; } = [];
}
