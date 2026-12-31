// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat.Contacts;

/// <summary>
/// Why a lifecycle transition was refused.
/// </summary>
public enum TransitionRejection : byte
{
    /// <summary>The transition is allowed.</summary>
    None = 0,

    /// <summary>The record is no longer pending.</summary>
    NotPending = 1,

    /// <summary>The caller is not permitted to perform the action.</summary>
    WrongActor = 2,
}

/// <summary>
/// Role of the caller relative to a friend request.
/// </summary>
public enum FriendRequestActor : byte
{
    /// <summary>The member who sent the request.</summary>
    Sender = 1,

    /// <summary>The member the request was sent to.</summary>
    Recipient = 2,

    /// <summary>Any other member.</summary>
    Other = 3,
}

/// <summary>
/// Action applied to a friend request.
/// </summary>
public enum FriendRequestAction : byte
{
    /// <summary>Recipient accepts.</summary>
    Accept = 1,

    /// <summary>Recipient rejects.</summary>
    Reject = 2,

    /// <summary>Sender cancels.</summary>
    Cancel = 3,
}

/// <summary>
/// Result of resolving a new request against an existing pending request between the same pair.
/// </summary>
public enum CounterRequestOutcome : byte
{
    /// <summary>No pending request exists; create a new one.</summary>
    CreateNew = 1,

    /// <summary>The existing request came from the new recipient; accept it.</summary>
    AutoAccept = 2,

    /// <summary>The same sender already has a pending request.</summary>
    AlreadyPending = 3,
}

/// <summary>
/// Outcome of a friend request transition decision.
/// </summary>
/// <param name="Allowed">Whether the transition is legal.</param>
/// <param name="NewStatus">Resulting status; equals the input status when not allowed.</param>
/// <param name="Rejection">Reason for refusal, or <see cref="TransitionRejection.None"/>.</param>
public readonly record struct FriendRequestTransition(bool Allowed, FriendRequestStatus NewStatus, TransitionRejection Rejection);

/// <summary>
/// Pure transition table for friend requests.
/// </summary>
public static class FriendRequestTransitions
{
    /// <summary>Resolves the caller's role for a request.</summary>
    /// <param name="actor">Calling member.</param>
    /// <param name="sender">Request sender.</param>
    /// <param name="recipient">Request recipient.</param>
    /// <returns>The caller's role.</returns>
    public static FriendRequestActor ResolveActor(MemberId actor, MemberId sender, MemberId recipient)
    {
        if (actor == sender)
        {
            return FriendRequestActor.Sender;
        }

        return actor == recipient ? FriendRequestActor.Recipient : FriendRequestActor.Other;
    }

    /// <summary>Maps the respond flag to an action.</summary>
    /// <param name="accept">True to accept, false to reject.</param>
    /// <returns>The action.</returns>
    public static FriendRequestAction ActionFor(bool accept)
        => accept ? FriendRequestAction.Accept : FriendRequestAction.Reject;

    /// <summary>Status reached by an action.</summary>
    /// <param name="action">The action.</param>
    /// <returns>The target status.</returns>
    public static FriendRequestStatus TargetStatus(FriendRequestAction action) => action switch
    {
        FriendRequestAction.Accept => FriendRequestStatus.Accepted,
        FriendRequestAction.Reject => FriendRequestStatus.Rejected,
        FriendRequestAction.Cancel => FriendRequestStatus.Cancelled,
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    /// <summary>Decides whether an action is legal.</summary>
    /// <param name="current">Current status.</param>
    /// <param name="actor">Caller role.</param>
    /// <param name="action">Requested action.</param>
    /// <returns>The decision.</returns>
    public static FriendRequestTransition Decide(FriendRequestStatus current, FriendRequestActor actor, FriendRequestAction action)
    {
        FriendRequestActor required = action == FriendRequestAction.Cancel
            ? FriendRequestActor.Sender
            : FriendRequestActor.Recipient;

        if (actor != required)
        {
            return new FriendRequestTransition(false, current, TransitionRejection.WrongActor);
        }

        if (current != FriendRequestStatus.Pending)
        {
            return new FriendRequestTransition(false, current, TransitionRejection.NotPending);
        }

        return new FriendRequestTransition(true, TargetStatus(action), TransitionRejection.None);
    }

    /// <summary>Resolves a new request against any pending request between the pair.</summary>
    /// <param name="hasPendingBetweenPair">Whether a pending request exists.</param>
    /// <param name="existingSenderId">Sender of the existing pending request.</param>
    /// <param name="newRecipientId">Recipient of the new request.</param>
    /// <returns>The outcome.</returns>
    public static CounterRequestOutcome ResolveCounterRequest(bool hasPendingBetweenPair, MemberId existingSenderId, MemberId newRecipientId)
    {
        if (!hasPendingBetweenPair)
        {
            return CounterRequestOutcome.CreateNew;
        }

        return existingSenderId == newRecipientId
            ? CounterRequestOutcome.AutoAccept
            : CounterRequestOutcome.AlreadyPending;
    }
}
