// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;

namespace Nx.Domain.Omnichannel.Conversations;

/// <summary>Pure rules of conversation marker (pin, mute, manual unread) sync: limits, back-off and acceptance.</summary>
public static class ConversationMarkerPolicy
{
    /// <summary>Maximum rows claimed per account per pass.</summary>
    public const int ClaimLimit = 20;

    /// <summary>Attempt ceiling after which a failing intent is reverted instead of rescheduled.</summary>
    public const int MaxAttempts = 8;

    /// <summary>Wait between two provider calls of one account.</summary>
    public static readonly TimeSpan CallSpacing = TimeSpan.FromMilliseconds(500);

    /// <summary>Age after which an intent is reverted instead of sent.</summary>
    public static readonly TimeSpan MaxIntentAge = TimeSpan.FromHours(24);

    /// <summary>Longest accepted mute that is not forever.</summary>
    public static readonly TimeSpan MaxMuteDuration = TimeSpan.FromDays(365);

    /// <summary>Lease of a claimed row.</summary>
    public static readonly TimeSpan ClaimLease = TimeSpan.FromMinutes(2);

    /// <summary>First pause of an account after a provider block signal.</summary>
    public static readonly TimeSpan BlockBackoffStart = TimeSpan.FromMinutes(2);

    /// <summary>Longest pause of an account after consecutive block signals.</summary>
    public static readonly TimeSpan BlockBackoffMax = TimeSpan.FromMinutes(30);

    /// <summary>Wait between two periodic provider pulls of one account.</summary>
    public static readonly TimeSpan PullInterval = TimeSpan.FromMinutes(15);

    /// <summary>A provider mute end within this distance of the local end is the same mute (the provider recomputes the end from start plus duration).</summary>
    public static readonly TimeSpan MuteMatchTolerance = TimeSpan.FromMinutes(1);

    /// <summary>The mute end that means forever.</summary>
    public static readonly DateTimeOffset MuteForever = new(9999, 12, 31, 0, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan s_retryDelayStart = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_retryDelayMax = TimeSpan.FromMinutes(60);

    /// <summary>Returns whether a conversation of <paramref name="kind"/> may carry markers on a platform.</summary>
    /// <param name="kind">The conversation kind.</param>
    /// <param name="capabilities">The capability row of the conversation's channel.</param>
    /// <returns><see langword="true"/> for a direct conversation, or a group when the row has <c>Groups</c>; an undefined kind fails closed.</returns>
    public static bool AcceptsConversation(ChannelConversationKind kind, ChannelCapabilities capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        return capabilities.ThreadMarkers
            && kind switch
            {
                ChannelConversationKind.Direct => true,
                ChannelConversationKind.Group => capabilities.Groups,
                _ => false,
            };
    }

    /// <summary>Returns the closed-set error code recorded when a row is reverted because its conversation is not accepted.</summary>
    /// <param name="kind">The conversation kind of the rejected row.</param>
    /// <returns><c>group_not_supported</c> for a group, otherwise <c>invalid_intent</c>.</returns>
    public static string RejectionCode(ChannelConversationKind kind)
        => kind == ChannelConversationKind.Group ? "group_not_supported" : "invalid_intent";

    /// <summary>Validates the end of a mute that is switched on.</summary>
    /// <param name="until">The requested end (UTC).</param>
    /// <param name="now">Current UTC time.</param>
    /// <returns><see langword="true"/> for the forever sentinel, or an end in the future that is at most <see cref="MaxMuteDuration"/> away.</returns>
    public static bool ValidateMute(DateTimeOffset until, DateTimeOffset now)
        => until >= MuteForever || (until > now && until - now <= MaxMuteDuration);

    /// <summary>Back-off before the next attempt: 30 s, doubling, capped at 60 min.</summary>
    /// <param name="attempts">Failed attempts so far, at least 1.</param>
    /// <returns>The delay.</returns>
    public static TimeSpan RetryDelay(int attempts)
        => Doubling(s_retryDelayStart, s_retryDelayMax, attempts);

    /// <summary>The time of the next attempt, or <see langword="null"/> once <paramref name="attempts"/> reached <see cref="MaxAttempts"/> (revert).</summary>
    /// <param name="now">Current UTC time.</param>
    /// <param name="attempts">Failed attempts including the one that just failed.</param>
    /// <returns>The next attempt time, or <see langword="null"/>.</returns>
    public static DateTimeOffset? NextAttemptAt(DateTimeOffset now, int attempts)
        => attempts >= MaxAttempts ? null : now + RetryDelay(attempts);

    /// <summary>Pause of an account after consecutive provider block signals: 2 min, doubling, capped at 30 min.</summary>
    /// <param name="consecutiveBlocks">Consecutive block signals, at least 1.</param>
    /// <returns>The pause.</returns>
    public static TimeSpan BlockBackoff(int consecutiveBlocks)
        => Doubling(BlockBackoffStart, BlockBackoffMax, consecutiveBlocks);

    /// <summary>Returns whether an intent is too old to send.</summary>
    /// <param name="createdAt">When the latest intent of the row was recorded (a newer intent resets it).</param>
    /// <param name="now">Current UTC time.</param>
    /// <returns><see langword="true"/> when older than <see cref="MaxIntentAge"/>.</returns>
    public static bool IsExpired(DateTimeOffset createdAt, DateTimeOffset now) => now - createdAt > MaxIntentAge;

    /// <summary>Converts the mute end to the provider's seconds value.</summary>
    /// <param name="until">The mute end (UTC).</param>
    /// <param name="now">Current UTC time.</param>
    /// <returns><c>-1</c> for forever, otherwise the seconds left rounded up, at least 1.</returns>
    public static long MuteSeconds(DateTimeOffset until, DateTimeOffset now)
        => until >= MuteForever ? -1 : Math.Max(1L, (long)Math.Ceiling((until - now).TotalSeconds));

    private static TimeSpan Doubling(TimeSpan start, TimeSpan max, int count)
    {
        int doublings = Math.Clamp(count - 1, 0, 30);
        double ticks = start.Ticks * Math.Pow(2, doublings);
        return ticks >= max.Ticks ? max : TimeSpan.FromTicks((long)ticks);
    }
}
