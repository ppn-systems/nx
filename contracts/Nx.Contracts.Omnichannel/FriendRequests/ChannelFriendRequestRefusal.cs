// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.FriendRequests;

/// <summary>
/// Why a friend lookup or friend request was refused before anything was queued.
/// </summary>
public enum ChannelFriendRequestRefusal : byte
{
    /// <summary>Not refused.</summary>
    None = 0,

    /// <summary>The feature is switched off on this server.</summary>
    KillSwitchOff = 1,

    /// <summary>The channel platform has no friend requests.</summary>
    CapabilityUnsupported = 2,

    /// <summary>The channel account is not active.</summary>
    AccountNotActive = 3,

    /// <summary>The channel account is paused after the provider throttled it.</summary>
    AccountPaused = 4,

    /// <summary>The channel account reached its daily limit.</summary>
    DailyCapReached = 5,

    /// <summary>A request to the same contact was sent within the cooldown.</summary>
    CooldownActive = 6,

    /// <summary>No fresh successful lookup by this member exists for this account.</summary>
    LookupMissing = 7,

    /// <summary>The phone number is not valid.</summary>
    InvalidPhone = 8,

    /// <summary>The greeting is not valid.</summary>
    InvalidGreeting = 9,

    /// <summary>No sent request of this channel account can be withdrawn: unknown, not sent, already withdrawn or an undo is already in flight.</summary>
    UndoTargetMissing = 10,

    /// <summary>Another answer of this account is on its way, or one was made a moment ago.</summary>
    AnswerTooSoon = 11,

    /// <summary>The last answer of this card left a note; it may be answered again only after a while.</summary>
    AnswerWaiting = 12,

    /// <summary>This card was answered as often as it may be in a day.</summary>
    AnswerAttemptsUsed = 13,

    /// <summary>The person asked this account to be friends; that request is answered, not sent back.</summary>
    FriendRequestOpen = 14,
}
