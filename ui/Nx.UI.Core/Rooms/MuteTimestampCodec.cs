// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Models;

/// <summary>
/// Converts between nullable mute-expiration timestamps and the wire <c>mutedUntilUnixMs</c> sentinel
/// (<c>0</c> = unmuted, <c>-1</c> = indefinitely muted, positive = UTC Unix ms).
/// </summary>
public static class MuteTimestampCodec
{
    /// <summary>Converts a nullable expiration timestamp to its wire Unix-ms representation.</summary>
    public static long ToWireUnixMs(DateTimeOffset? mutedUntilUtc)
        => mutedUntilUtc is null
            ? 0L
            : (mutedUntilUtc.Value >= DateTimeOffset.MaxValue.AddDays(-1)
                ? -1L
                : mutedUntilUtc.Value.ToUnixTimeMilliseconds());

    /// <summary>Converts a wire Unix-ms value back to a nullable expiration timestamp.</summary>
    public static DateTimeOffset? FromWireUnixMs(long mutedUntilUnixMs)
        => mutedUntilUnixMs switch
        {
            < 0 => DateTimeOffset.MaxValue,
            0 => null,
            _ => DateTimeOffset.FromUnixTimeMilliseconds(mutedUntilUnixMs),
        };
}
