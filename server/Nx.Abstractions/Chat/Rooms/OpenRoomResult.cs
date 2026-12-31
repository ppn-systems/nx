// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Rooms;

/// <summary>
/// Outcome of opening a direct room or creating a channel.
/// </summary>
public sealed record OpenRoomResult
{
    /// <summary>Operation status.</summary>
    public required OpStatus Status { get; init; }

    /// <summary>Room identifier when <see cref="Status"/> is <see cref="OpStatus.Ok"/>.</summary>
    public RoomId RoomId { get; init; }

    /// <summary>Whether a new room was created.</summary>
    public bool Created { get; init; }

    /// <summary>Current room head sequence.</summary>
    public long LastSeq { get; init; }
}
