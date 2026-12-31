// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Board;

/// <summary>Command to create a poll.</summary>
public sealed record CreatePollCommand
{
    /// <summary>Target room identifier.</summary>
    public required RoomId RoomId { get; init; }

    /// <summary>Client-generated UUIDv7 idempotency key.</summary>
    public required Guid ClientMessageId { get; init; }

    /// <summary>The question.</summary>
    public required string Question { get; init; }

    /// <summary>The options as typed.</summary>
    public required IReadOnlyList<string> Options { get; init; }

    /// <summary>Whether a member may pick more than one option.</summary>
    public bool Multiple { get; init; }

    /// <summary>Whether nobody can see who voted.</summary>
    public bool Anonymous { get; init; }

    /// <summary>End time in UTC Unix milliseconds, or 0.</summary>
    public long ClosesAtUnixMs { get; init; }
}
