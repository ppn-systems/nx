// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Abstractions.Persistence.Chat.Rooms;

/// <summary>What a hide or a clear of one member's own view did.</summary>
public enum HistoryHideOutcome : byte
{
    /// <summary>No such message or membership.</summary>
    NotFound = 0,

    /// <summary>It was so already.</summary>
    Unchanged = 1,

    /// <summary>The member sees less than before.</summary>
    Changed = 2,
}
