// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Rooms;
using Nx.Infrastructure.Persistence.Chat.Contacts;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Xunit;

namespace Nx.Application.Tests.Chat.Contacts;

/// <summary>Locks the SQL guards to the Domain transition policies.</summary>
public sealed class ContactTransitionSqlParityTests
{
    [Fact]
    public void AcceptFriendRequest_SqlMatchesPolicy()
        => AssertUpdate(FriendshipSql.AcceptFriendRequestById, FriendRequestAction.Accept, "recipient_id = $3");

    [Fact]
    public void RejectFriendRequest_SqlMatchesPolicy()
        => AssertUpdate(FriendshipSql.RejectFriendRequestById, FriendRequestAction.Reject, "recipient_id = $3");

    [Fact]
    public void CancelFriendRequest_SqlMatchesPolicy()
        => AssertUpdate(FriendshipSql.CancelFriendRequestById, FriendRequestAction.Cancel, "sender_id = $3");

    [Fact]
    public void RespondRoomInvitation_SqlKeepsInviteeAndPendingGuard()
    {
        Assert.Contains("invitee_id = $3", RoomInvitationSql.RespondRoomInvitation, StringComparison.Ordinal);
        Assert.Contains($"status = {(short)RoomInvitationStatus.Pending}", RoomInvitationSql.RespondRoomInvitation, StringComparison.Ordinal);
    }

    [Fact]
    public void Inserts_StartAsPending()
    {
        Assert.Contains($"{(short)FriendRequestStatus.Pending}, $7", FriendshipSql.InsertFriendRequest, StringComparison.Ordinal);
        Assert.Contains($"{(short)RoomInvitationStatus.Pending}, $6", RoomInvitationSql.InsertRoomInvitation, StringComparison.Ordinal);
    }

    private static void AssertUpdate(string sql, FriendRequestAction action, string actorGuard)
    {
        Assert.Contains($"SET status = {(short)FriendRequestTransitions.TargetStatus(action)}", sql, StringComparison.Ordinal);
        Assert.Contains($"status = {(short)FriendRequestStatus.Pending}", sql, StringComparison.Ordinal);
        Assert.Contains(actorGuard, sql, StringComparison.Ordinal);
    }
}
