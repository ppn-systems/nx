// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Full transition table for <see cref="RoomInvitationTransitions"/>.</summary>
public sealed class RoomInvitationTransitionsTests
{
    /// <summary>Every status x actor x action combination.</summary>
    public static TheoryData<RoomInvitationStatus, RoomInvitationActor, RoomInvitationAction> AllRows()
    {
        TheoryData<RoomInvitationStatus, RoomInvitationActor, RoomInvitationAction> rows = [];
        foreach (RoomInvitationStatus status in Enum.GetValues<RoomInvitationStatus>())
        {
            foreach (RoomInvitationActor actor in Enum.GetValues<RoomInvitationActor>())
            {
                foreach (RoomInvitationAction action in Enum.GetValues<RoomInvitationAction>())
                {
                    rows.Add(status, actor, action);
                }
            }
        }

        return rows;
    }

    [Theory]
    [MemberData(nameof(AllRows))]
    public void Decide_FullTable_MatchesExpected(RoomInvitationStatus status, RoomInvitationActor actor, RoomInvitationAction action)
    {
        bool expected = status == RoomInvitationStatus.Pending && actor == RoomInvitationActor.Invitee;

        RoomInvitationTransition result = RoomInvitationTransitions.Decide(status, actor, action);

        Assert.Equal(expected, result.Allowed);
        if (expected)
        {
            Assert.Equal(
                action == RoomInvitationAction.Accept ? RoomInvitationStatus.Accepted : RoomInvitationStatus.Rejected,
                result.NewStatus);
            Assert.NotEqual(RoomInvitationStatus.Cancelled, result.NewStatus);
        }
        else
        {
            Assert.Equal(status, result.NewStatus);
        }
    }

    [Fact]
    public void Decide_DeclineByInvitee_Rejected()
    {
        Assert.Equal(
            RoomInvitationStatus.Rejected,
            RoomInvitationTransitions.Decide(RoomInvitationStatus.Pending, RoomInvitationActor.Invitee, RoomInvitationAction.Decline).NewStatus);
    }

    [Fact]
    public void Decide_InviterCannotRespond_WrongActor()
    {
        Assert.Equal(
            TransitionRejection.WrongActor,
            RoomInvitationTransitions.Decide(RoomInvitationStatus.Pending, RoomInvitationActor.Inviter, RoomInvitationAction.Accept).Rejection);
    }

    [Fact]
    public void CancelledStatus_IsTerminal_NoActionReaches()
    {
        foreach (RoomInvitationStatus status in Enum.GetValues<RoomInvitationStatus>())
        {
            foreach (RoomInvitationActor actor in Enum.GetValues<RoomInvitationActor>())
            {
                foreach (RoomInvitationAction action in Enum.GetValues<RoomInvitationAction>())
                {
                    RoomInvitationTransition r = RoomInvitationTransitions.Decide(status, actor, action);
                    Assert.False(r.Allowed && r.NewStatus == RoomInvitationStatus.Cancelled);
                }
            }
        }
    }

    [Fact]
    public void ResolveActor_Invitee_Inviter_Other()
    {
        MemberId inviter = new(Guid.NewGuid());
        MemberId invitee = new(Guid.NewGuid());
        MemberId other = new(Guid.NewGuid());
        Assert.Equal(RoomInvitationActor.Invitee, RoomInvitationTransitions.ResolveActor(invitee, inviter, invitee));
        Assert.Equal(RoomInvitationActor.Inviter, RoomInvitationTransitions.ResolveActor(inviter, inviter, invitee));
        Assert.Equal(RoomInvitationActor.Other, RoomInvitationTransitions.ResolveActor(other, inviter, invitee));
    }

    [Fact]
    public void ActionFor_TrueIsAccept_FalseIsDecline()
    {
        Assert.Equal(RoomInvitationAction.Accept, RoomInvitationTransitions.ActionFor(true));
        Assert.Equal(RoomInvitationAction.Decline, RoomInvitationTransitions.ActionFor(false));
    }
}
