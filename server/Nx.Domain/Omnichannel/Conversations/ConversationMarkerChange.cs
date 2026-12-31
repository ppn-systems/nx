// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Conversations;

namespace Nx.Domain.Omnichannel.Conversations;

/// <summary>One requested change of a conversation marker: pin, mute or manual unread, switched on or off.</summary>
public sealed record ConversationMarkerChange
{
    private ConversationMarkerChange(ConversationMarkerKind kind, bool enabled, DateTimeOffset? muteUntil)
    {
        this.Kind = kind;
        this.Enabled = enabled;
        this.MuteUntil = muteUntil;
    }

    /// <summary>Gets which marker changes.</summary>
    public ConversationMarkerKind Kind { get; }

    /// <summary>Gets whether the marker is switched on.</summary>
    public bool Enabled { get; }

    /// <summary>Gets the end of the mute (UTC); only set for a mute that is switched on.</summary>
    public DateTimeOffset? MuteUntil { get; }

    /// <summary>Creates a pin change.</summary>
    /// <param name="pinned">Whether the conversation is pinned.</param>
    /// <returns>The change.</returns>
    public static ConversationMarkerChange Pin(bool pinned) => new(ConversationMarkerKind.Pin, pinned, null);

    /// <summary>Creates a manual-unread change.</summary>
    /// <param name="unread">Whether the conversation is marked unread.</param>
    /// <returns>The change.</returns>
    public static ConversationMarkerChange ManualUnread(bool unread) => new(ConversationMarkerKind.ManualUnread, unread, null);

    /// <summary>Creates a mute until an absolute time.</summary>
    /// <param name="until">End of the mute (UTC).</param>
    /// <returns>The change.</returns>
    public static ConversationMarkerChange Mute(DateTimeOffset until) => new(ConversationMarkerKind.Mute, true, until);

    /// <summary>Creates a mute that never ends.</summary>
    /// <returns>The change.</returns>
    public static ConversationMarkerChange MuteForever() => new(ConversationMarkerKind.Mute, true, ConversationMarkerPolicy.MuteForever);

    /// <summary>Creates a change that lifts the mute.</summary>
    /// <returns>The change.</returns>
    public static ConversationMarkerChange Unmute() => new(ConversationMarkerKind.Mute, false, null);

    /// <summary>Builds a change from the wire fields.</summary>
    /// <param name="kind">The marker kind.</param>
    /// <param name="enabled">Whether the marker is switched on.</param>
    /// <param name="muteUntilUnixMs">Mute end as Unix milliseconds, <c>-1</c> for forever, <c>0</c> when unused.</param>
    /// <param name="change">The change when the fields are valid.</param>
    /// <returns><see langword="false"/> for an undefined kind, for a mute that is on with a value that is neither <c>-1</c> nor a positive time, and for a non-mute kind with a value.</returns>
    public static bool TryFromWire(ConversationMarkerKind kind, bool enabled, long muteUntilUnixMs, out ConversationMarkerChange change)
    {
        change = Unmute();
        switch (kind)
        {
            case ConversationMarkerKind.Pin:
            case ConversationMarkerKind.ManualUnread:
                if (muteUntilUnixMs != 0)
                {
                    return false;
                }

                change = kind == ConversationMarkerKind.Pin ? Pin(enabled) : ManualUnread(enabled);
                return true;
            case ConversationMarkerKind.Mute:
                if (!enabled)
                {
                    change = Unmute();
                    return true;
                }

                if (muteUntilUnixMs == -1)
                {
                    change = MuteForever();
                    return true;
                }

                if (muteUntilUnixMs <= 0 || muteUntilUnixMs > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
                {
                    return false;
                }

                change = Mute(DateTimeOffset.FromUnixTimeMilliseconds(muteUntilUnixMs));
                return true;
            default:
                return false;
        }
    }
}
