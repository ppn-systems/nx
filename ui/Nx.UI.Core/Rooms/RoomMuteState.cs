// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Localization;

namespace Nx.UI.Core.Rooms;

/// <summary>Evaluates a timed room mute against the clock instead of trusting the stored flag.</summary>
public static class RoomMuteState
{
    /// <summary>True while the mute is in force: a timestamp must lie in the future, otherwise the legacy flag decides.</summary>
    public static bool IsActive(ConversationRoomItem room, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(room);
        return room.MutedUntilUtc is { } until ? until > nowUtc : room.IsMuted;
    }

    /// <summary>True when the deadline is the "until I turn it back on" sentinel (same threshold as the wire codec).</summary>
    public static bool IsIndefinite(DateTimeOffset until) => until >= DateTimeOffset.MaxValue.AddDays(-1);

    /// <summary>
    /// The sentence that says until when the room is muted, in <paramref name="zone"/>; empty when no mute is in force.
    /// The day is left out when the mute ends today.
    /// </summary>
    public static string Describe(ConversationRoomItem room, DateTimeOffset nowUtc, TimeZoneInfo zone, LocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(localization);
        if (!IsActive(room, nowUtc))
        {
            return string.Empty;
        }

        if (room.MutedUntilUtc is not { } until || IsIndefinite(until))
        {
            return localization.RoomMutedIndefinitely;
        }

        DateTime end = TimeZoneInfo.ConvertTime(until, zone).DateTime;
        bool today = end.Date == TimeZoneInfo.ConvertTime(nowUtc, zone).Date;
        return localization.Format(today ? nameof(LocalizationService.RoomMutedUntilTimeFormat) : nameof(LocalizationService.RoomMutedUntilDayFormat), end);
    }

    /// <summary>Wire <c>mutedUntilUnixMs</c> to send for the room: <c>0</c> once the mute has expired.</summary>
    public static long ToWireUnixMs(ConversationRoomItem room, DateTimeOffset nowUtc)
        => IsActive(room, nowUtc) ? MuteTimestampCodec.ToWireUnixMs(room.MutedUntilUtc) : 0L;
}
