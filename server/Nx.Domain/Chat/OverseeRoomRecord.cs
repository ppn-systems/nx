// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat;

/// <summary>
/// Read-only projection of a channel an auditor may review in oversee mode.
/// </summary>
public sealed record OverseeRoomRecord
{
    /// <summary>Room identifier.</summary>
    public required RoomId RoomId { get; init; }

    /// <summary>Room kind (public or private channel).</summary>
    public required RoomKind Kind { get; init; }

    /// <summary>Channel name, or empty when unset.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Channel topic, or empty when unset.</summary>
    public string Topic { get; init; } = string.Empty;

    /// <summary>Current head sequence of the room timeline.</summary>
    public long LastSeq { get; init; }

    /// <summary>Current member count.</summary>
    public int MemberCount { get; init; }

    /// <summary>UTC archival timestamp, or <see langword="null"/> when active.</summary>
    public DateTimeOffset? ArchivedAt { get; init; }
}
