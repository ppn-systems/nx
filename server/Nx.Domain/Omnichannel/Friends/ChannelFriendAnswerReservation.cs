// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Friends;

/// <summary>What reserving an answer of a received friend request, or closing its card, came to.</summary>
public enum ChannelFriendAnswerReservationOutcome
{
    /// <summary>Done: the answer is queued, or the card is closed.</summary>
    Done,

    /// <summary>There is no such card or account.</summary>
    NotFound,

    /// <summary>The card is not in a state that allows it.</summary>
    Conflict,

    /// <summary>Another answer of the account is on its way, or one was made a moment ago.</summary>
    TooSoon,

    /// <summary>The last answer of the card left a note too recently.</summary>
    Waiting,

    /// <summary>The card was answered as often as it may be in a day.</summary>
    AttemptsUsed,

    /// <summary>The account reached its daily limit of answers.</summary>
    DailyCapReached,
}

/// <summary>The outcome and the card as stored afterwards.</summary>
/// <param name="Outcome">What it came to.</param>
/// <param name="Invite">The card, or <see langword="null"/> when there is none.</param>
public readonly record struct ChannelFriendAnswerReservation(
    ChannelFriendAnswerReservationOutcome Outcome,
    ChannelFriendInviteRecord? Invite = null);
