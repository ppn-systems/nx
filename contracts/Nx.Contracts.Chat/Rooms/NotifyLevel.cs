// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Chat.Rooms;

/// <summary>
/// Per-room notification preference for a room member.
/// </summary>
public enum NotifyLevel : byte
{
    /// <summary>Use the room kind default (All for DM and private channels; Mentions for public channels).</summary>
    Default = 0,

    /// <summary>Notify for every user message in the room.</summary>
    All = 1,

    /// <summary>Notify only on direct mentions, <c>@all</c>, or inline quote-replies.</summary>
    Mentions = 2,

    /// <summary>Suppress notifications for this room except direct mentions.</summary>
    None = 3,
}
