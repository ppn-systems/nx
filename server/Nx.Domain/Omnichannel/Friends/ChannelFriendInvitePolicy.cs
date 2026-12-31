// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.FriendRequests;

namespace Nx.Domain.Omnichannel.Friends;

/// <summary>Pure rules of received friend requests and of the answers to them.</summary>
public static class ChannelFriendInvitePolicy
{
    /// <summary>Longest greeting of a received request that is stored, in UTF-16 code units.</summary>
    public const int MaxGreetingChars = 500;

    /// <summary>Least time between two answers of one account.</summary>
    public static readonly TimeSpan MinSpacing = TimeSpan.FromSeconds(3);

    /// <summary>Most answers of one account in <see cref="ChannelFriendRequestPolicy.Window"/>.</summary>
    public const int DailyCap = 300;

    /// <summary>How long a card that was given back with a note cannot be answered again.</summary>
    public static readonly TimeSpan RetryWait = TimeSpan.FromMinutes(10);

    /// <summary>Most answers of one card in <see cref="ChannelFriendRequestPolicy.Window"/>.</summary>
    public const int AttemptsPerCard = 3;

    /// <summary>Refusals in a row with a reason nobody knows that pause the account as a block does.</summary>
    public const int RefusalStreak = 3;

    /// <summary>Error code of a refusal with a reason nobody knows.</summary>
    public const string UnexplainedRefusalCode = "rejected";

    /// <summary>
    /// A request that names neither a control nor a time is the open one again while that one is younger than this; after a
    /// declined or withdrawn card it is a new one only when the card was closed longer ago than this.
    /// </summary>
    public static readonly TimeSpan RepeatWindow = TimeSpan.FromHours(24);

    /// <summary>Whether an agent may close this card without asking the provider.</summary>
    /// <param name="invite">The card.</param>
    /// <returns><see langword="true"/> for a waiting card whose last answer left a note.</returns>
    public static bool CanDismiss(ChannelFriendInviteRecord invite)
    {
        ArgumentNullException.ThrowIfNull(invite);
        return invite.State == ChannelFriendInviteState.Waiting && invite.Note != ChannelFriendInviteNote.None;
    }
}
