// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Chat;

/// <summary>
/// Per-room notification preference for a room member.
/// </summary>
public enum NotifyLevel : short
{
    /// <summary>Use the room kind default (All for DM/small private; Mentions for public/large channels).</summary>
    Default = 0,

    /// <summary>Notify for every user message in the room.</summary>
    All = 1,

    /// <summary>Notify only on direct mentions, <c>@all</c>, or inline quote-replies.</summary>
    Mentions = 2,

    /// <summary>Suppress push notifications for this room.</summary>
    None = 3,
}
