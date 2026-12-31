// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Domain.Omnichannel.Friends;

namespace Nx.Domain.Omnichannel.Polls;

/// <summary>The part of an earlier act that the limits look at.</summary>
/// <param name="Kind">What was asked for.</param>
/// <param name="Status">Where it stands.</param>
/// <param name="ConversationId">Group of the act.</param>
/// <param name="CreatedAt">When it was asked for.</param>
/// <param name="UpdatedAt">When it last changed.</param>
public readonly record struct ChannelPollActionHistory(
    ChannelPollActionKind Kind,
    ChannelPollActionStatus Status,
    Guid ConversationId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>Limits and pauses of the poll acts of one channel account.</summary>
public static class ChannelPollActionPolicy
{
    /// <summary>Lifetime of a queued act.</summary>
    public static readonly TimeSpan CommandLifetime = TimeSpan.FromSeconds(120);

    /// <summary>How long after <see cref="CommandLifetime"/> an act without an answer is ended by the Host.</summary>
    public static readonly TimeSpan ExpiryGrace = TimeSpan.FromSeconds(15);

    /// <summary>The window of the daily limits and of the pauses.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(24);

    /// <summary>Minimum spacing of votes and ends.</summary>
    public static readonly TimeSpan VoteSpacing = TimeSpan.FromSeconds(3);

    /// <summary>Most votes and ends in a minute.</summary>
    public const int VotesPerMinute = 6;

    /// <summary>Most votes and ends in <see cref="Window"/>.</summary>
    public const int VotesPerDay = 60;

    /// <summary>Minimum spacing of creates.</summary>
    public static readonly TimeSpan CreateSpacing = TimeSpan.FromSeconds(60);

    /// <summary>Minimum spacing of creates in one group.</summary>
    public static readonly TimeSpan GroupCreateSpacing = TimeSpan.FromMinutes(10);

    /// <summary>Most creates in <see cref="Window"/>.</summary>
    public const int CreatesPerDay = 10;

    /// <summary>This many refusals in a row pause the account.</summary>
    public const int RefusalsInARow = 3;

    /// <summary>Why an act may not be asked for now.</summary>
    /// <param name="recent">The acts of the account inside <see cref="Window"/>.</param>
    /// <param name="kind">What is asked for.</param>
    /// <param name="conversationId">Group of the act.</param>
    /// <param name="now">Now.</param>
    /// <returns>A short code, or <see langword="null"/> when it may.</returns>
    public static string? Refusal(IReadOnlyList<ChannelPollActionHistory> recent, ChannelPollActionKind kind, Guid conversationId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(recent);
        if (IsPaused(recent, now))
        {
            return "paused";
        }

        // An act that never left counts for nothing.
        bool create = kind == ChannelPollActionKind.Create;
        ChannelPollActionHistory[] counted = [.. recent
            .Where(act => act.Status != ChannelPollActionStatus.NotStarted
                && act.Kind == ChannelPollActionKind.Create == create
                && now - act.CreatedAt < Window)];
        if (counted.Any(act => now - act.CreatedAt < (create ? CreateSpacing : VoteSpacing)))
        {
            return "too_soon";
        }

        if (create)
        {
            if (counted.Any(act => act.ConversationId == conversationId && now - act.CreatedAt < GroupCreateSpacing))
            {
                return "group_limit";
            }

            return counted.Length >= CreatesPerDay ? "daily_limit" : null;
        }

        if (counted.Count(act => now - act.CreatedAt < TimeSpan.FromMinutes(1)) >= VotesPerMinute)
        {
            return "minute_limit";
        }

        return counted.Length >= VotesPerDay ? "daily_limit" : null;
    }

    private static bool IsPaused(IReadOnlyList<ChannelPollActionHistory> recent, DateTimeOffset now)
    {
        ChannelPollActionHistory[] blocked = [.. recent
            .Where(act => act.Status == ChannelPollActionStatus.Blocked && now - act.CreatedAt < Window)];
        if (blocked.Length > 0 && now < blocked.Max(static act => act.UpdatedAt) + ChannelFriendRequestPolicy.PauseFor(blocked.Length))
        {
            return true;
        }

        // Only what the provider was asked says something about how it takes this account.
        ChannelPollActionHistory[] last = [.. recent
            .Where(static act => act.Status is ChannelPollActionStatus.Done or ChannelPollActionStatus.Refused
                or ChannelPollActionStatus.Blocked or ChannelPollActionStatus.Unknown)
            .OrderByDescending(static act => act.UpdatedAt)
            .Take(RefusalsInARow)];
        return last.Length == RefusalsInARow
            && last.All(static act => act.Status == ChannelPollActionStatus.Refused)
            && now < last[0].UpdatedAt + ChannelFriendRequestPolicy.PauseFor(1);
    }
}
