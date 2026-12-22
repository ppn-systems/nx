// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Full transition table for <see cref="FriendRequestTransitions"/>.</summary>
public sealed class FriendRequestTransitionsTests
{
    /// <summary>Every status x actor x action combination.</summary>
    public static TheoryData<FriendRequestStatus, FriendRequestActor, FriendRequestAction> AllRows()
    {
        TheoryData<FriendRequestStatus, FriendRequestActor, FriendRequestAction> rows = [];
        foreach (FriendRequestStatus status in Enum.GetValues<FriendRequestStatus>())
        {
            foreach (FriendRequestActor actor in Enum.GetValues<FriendRequestActor>())
            {
                foreach (FriendRequestAction action in Enum.GetValues<FriendRequestAction>())
                {
                    rows.Add(status, actor, action);
                }
            }
        }

        return rows;
    }

    [Theory]
    [MemberData(nameof(AllRows))]
    public void Decide_FullTable_MatchesExpected(FriendRequestStatus status, FriendRequestActor actor, FriendRequestAction action)
    {
        bool expected = status == FriendRequestStatus.Pending
            && ((actor == FriendRequestActor.Recipient && action != FriendRequestAction.Cancel)
                || (actor == FriendRequestActor.Sender && action == FriendRequestAction.Cancel));

        FriendRequestTransition result = FriendRequestTransitions.Decide(status, actor, action);

        Assert.Equal(expected, result.Allowed);
        if (expected)
        {
            Assert.Equal(FriendRequestTransitions.TargetStatus(action), result.NewStatus);
            Assert.Equal(TransitionRejection.None, result.Rejection);
        }
        else
        {
            Assert.Equal(status, result.NewStatus);
            Assert.NotEqual(TransitionRejection.None, result.Rejection);
        }
    }

    [Fact]
    public void Decide_RecipientAccepts_Pending_Allowed()
    {
        FriendRequestTransition r = FriendRequestTransitions.Decide(FriendRequestStatus.Pending, FriendRequestActor.Recipient, FriendRequestAction.Accept);
        Assert.True(r.Allowed);
        Assert.Equal(FriendRequestStatus.Accepted, r.NewStatus);
    }

    [Fact]
    public void Decide_WrongActor_TakesPrecedenceOverNotPending()
    {
        FriendRequestTransition r = FriendRequestTransitions.Decide(FriendRequestStatus.Accepted, FriendRequestActor.Other, FriendRequestAction.Accept);
        Assert.Equal(TransitionRejection.WrongActor, r.Rejection);
        Assert.Equal(TransitionRejection.WrongActor, FriendRequestTransitions.Decide(FriendRequestStatus.Pending, FriendRequestActor.Sender, FriendRequestAction.Accept).Rejection);
    }

    [Theory]
    [InlineData(FriendRequestStatus.Accepted)]
    [InlineData(FriendRequestStatus.Rejected)]
    [InlineData(FriendRequestStatus.Cancelled)]
    public void Decide_RecipientAcceptsNonPending_ReturnsNotPending(FriendRequestStatus status)
    {
        FriendRequestTransition r = FriendRequestTransitions.Decide(status, FriendRequestActor.Recipient, FriendRequestAction.Accept);
        Assert.False(r.Allowed);
        Assert.Equal(TransitionRejection.NotPending, r.Rejection);
    }

    [Fact]
    public void Decide_Disallowed_KeepsCurrentStatus()
    {
        FriendRequestTransition r = FriendRequestTransitions.Decide(FriendRequestStatus.Rejected, FriendRequestActor.Recipient, FriendRequestAction.Accept);
        Assert.Equal(FriendRequestStatus.Rejected, r.NewStatus);
    }

    [Fact]
    public void ResolveActor_Sender_Recipient_Other()
    {
        MemberId s = new(Guid.NewGuid());
        MemberId r = new(Guid.NewGuid());
        MemberId o = new(Guid.NewGuid());
        Assert.Equal(FriendRequestActor.Sender, FriendRequestTransitions.ResolveActor(s, s, r));
        Assert.Equal(FriendRequestActor.Recipient, FriendRequestTransitions.ResolveActor(r, s, r));
        Assert.Equal(FriendRequestActor.Other, FriendRequestTransitions.ResolveActor(o, s, r));
    }

    [Fact]
    public void ActionFor_TrueIsAccept_FalseIsReject()
    {
        Assert.Equal(FriendRequestAction.Accept, FriendRequestTransitions.ActionFor(true));
        Assert.Equal(FriendRequestAction.Reject, FriendRequestTransitions.ActionFor(false));
    }

    [Fact]
    public void ResolveCounterRequest_NoPending_CreateNew()
    {
        MemberId a = new(Guid.NewGuid());
        Assert.Equal(CounterRequestOutcome.CreateNew, FriendRequestTransitions.ResolveCounterRequest(false, MemberId.Empty, a));
    }

    [Fact]
    public void ResolveCounterRequest_ExistingFromRecipient_AutoAccept()
    {
        MemberId a = new(Guid.NewGuid());
        Assert.Equal(CounterRequestOutcome.AutoAccept, FriendRequestTransitions.ResolveCounterRequest(true, a, a));
    }

    [Fact]
    public void ResolveCounterRequest_ExistingFromSameSender_AlreadyPending()
    {
        MemberId a = new(Guid.NewGuid());
        MemberId b = new(Guid.NewGuid());
        Assert.Equal(CounterRequestOutcome.AlreadyPending, FriendRequestTransitions.ResolveCounterRequest(true, a, b));
    }

    [Fact]
    public void AutoAccept_TargetsAccepted()
    {
        Assert.Equal(
            FriendRequestStatus.Accepted,
            FriendRequestTransitions.Decide(FriendRequestStatus.Pending, FriendRequestActor.Recipient, FriendRequestAction.Accept).NewStatus);
    }
}
