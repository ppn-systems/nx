// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Chat.Contacts;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat.Rooms;

/// <summary>
/// Role of the caller relative to a room invitation.
/// </summary>
public enum RoomInvitationActor : byte
{
    /// <summary>The invited member.</summary>
    Invitee = 1,

    /// <summary>The member who sent the invitation.</summary>
    Inviter = 2,

    /// <summary>Any other member.</summary>
    Other = 3,
}

/// <summary>
/// Action applied to a room invitation.
/// </summary>
public enum RoomInvitationAction : byte
{
    /// <summary>Invitee accepts.</summary>
    Accept = 1,

    /// <summary>Invitee declines.</summary>
    Decline = 2,
}

/// <summary>
/// Outcome of a room invitation transition decision.
/// </summary>
/// <param name="Allowed">Whether the transition is legal.</param>
/// <param name="NewStatus">Resulting status; equals the input status when not allowed.</param>
/// <param name="Rejection">Reason for refusal, or <see cref="TransitionRejection.None"/>.</param>
public readonly record struct RoomInvitationTransition(bool Allowed, RoomInvitationStatus NewStatus, TransitionRejection Rejection);

/// <summary>
/// Pure transition table for room invitations.
/// </summary>
public static class RoomInvitationTransitions
{
    /// <summary>Resolves the caller's role for an invitation.</summary>
    /// <param name="actor">Calling member.</param>
    /// <param name="inviter">Invitation sender.</param>
    /// <param name="invitee">Invited member.</param>
    /// <returns>The caller's role.</returns>
    public static RoomInvitationActor ResolveActor(MemberId actor, MemberId inviter, MemberId invitee)
    {
        if (actor == invitee)
        {
            return RoomInvitationActor.Invitee;
        }

        return actor == inviter ? RoomInvitationActor.Inviter : RoomInvitationActor.Other;
    }

    /// <summary>Maps the respond flag to an action.</summary>
    /// <param name="accept">True to accept, false to decline.</param>
    /// <returns>The action.</returns>
    public static RoomInvitationAction ActionFor(bool accept)
        => accept ? RoomInvitationAction.Accept : RoomInvitationAction.Decline;

    /// <summary>Status reached by an action.</summary>
    /// <param name="action">The action.</param>
    /// <returns>The target status.</returns>
    public static RoomInvitationStatus TargetStatus(RoomInvitationAction action)
        => action == RoomInvitationAction.Accept ? RoomInvitationStatus.Accepted : RoomInvitationStatus.Rejected;

    /// <summary>Decides whether an action is legal.</summary>
    /// <param name="current">Current status.</param>
    /// <param name="actor">Caller role.</param>
    /// <param name="action">Requested action.</param>
    /// <returns>The decision.</returns>
    public static RoomInvitationTransition Decide(RoomInvitationStatus current, RoomInvitationActor actor, RoomInvitationAction action)
    {
        if (actor != RoomInvitationActor.Invitee)
        {
            return new RoomInvitationTransition(false, current, TransitionRejection.WrongActor);
        }

        if (current != RoomInvitationStatus.Pending)
        {
            return new RoomInvitationTransition(false, current, TransitionRejection.NotPending);
        }

        return new RoomInvitationTransition(true, TargetStatus(action), TransitionRejection.None);
    }
}
