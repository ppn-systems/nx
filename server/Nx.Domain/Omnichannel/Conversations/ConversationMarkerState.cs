// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Conversations;

/// <summary>The effective Nx value of the pin, mute and manual-unread markers of one conversation.</summary>
public sealed record ConversationMarkerState
{
    /// <summary>Gets whether the conversation is pinned.</summary>
    public bool Pinned { get; init; }

    /// <summary>Gets the end of the mute (UTC), or <see langword="null"/> when never muted; a past value means the mute expired.</summary>
    public DateTimeOffset? MutedUntil { get; init; }

    /// <summary>Gets whether the conversation is manually marked unread.</summary>
    public bool ManualUnread { get; init; }

    /// <summary>Gets the mute end as Unix milliseconds: <c>0</c> not muted, <c>-1</c> forever, otherwise the time.</summary>
    public long MutedUntilUnixMs
        => this.MutedUntil is not DateTimeOffset until
            ? 0
            : until >= ConversationMarkerPolicy.MuteForever ? -1 : until.ToUnixTimeMilliseconds();

    /// <summary>Returns whether the conversation is muted at <paramref name="now"/>.</summary>
    /// <param name="now">The time to evaluate at.</param>
    /// <returns><see langword="true"/> while the mute end lies after <paramref name="now"/>.</returns>
    public bool IsMuted(DateTimeOffset now) => this.MutedUntil is DateTimeOffset until && until > now;
}
