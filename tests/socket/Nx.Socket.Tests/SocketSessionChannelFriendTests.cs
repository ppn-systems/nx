// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Contracts.Omnichannel.FriendRequests.C2S;
using Nx.Contracts.Omnichannel.FriendRequests.S2C;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionChannelFriendTests
{
    public static TheoryData<ChannelFriendRequestRefusal> Refusals => [.. Enum.GetValues<ChannelFriendRequestRefusal>()];

    public static TheoryData<ChannelFriendRequestStatus> Statuses => [.. Enum.GetValues<ChannelFriendRequestStatus>()];

    [Fact]
    public void Opcodes_MatchContract()
    {
        Assert.Equal((ushort)0x4070, FindChannelFriendByPhone.StaticOpCode);
        Assert.Equal((ushort)0x4071, ChannelFriendRequestStartedReply.StaticOpCode);
        Assert.Equal((ushort)0x4072, SendChannelFriendRequest.StaticOpCode);
        Assert.Equal((ushort)0x4073, UndoChannelFriendRequest.StaticOpCode);
        Assert.Equal((ushort)0x4074, GetChannelFriendRequest.StaticOpCode);
        Assert.Equal((ushort)0x4075, GetChannelFriendRequestReply.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.FindChannelFriendByPhone, FindChannelFriendByPhone.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.ChannelFriendRequestStartedReply, ChannelFriendRequestStartedReply.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.SendChannelFriendRequest, SendChannelFriendRequest.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.UndoChannelFriendRequest, UndoChannelFriendRequest.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.GetChannelFriendRequest, GetChannelFriendRequest.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.GetChannelFriendRequestReply, GetChannelFriendRequestReply.StaticOpCode);
    }

    [Fact]
    public void PopulateFindChannelFriendByPhone_RoundTripsAccountAndPhone()
    {
        Guid account = Guid.CreateVersion7();
        using FindChannelFriendByPhone req = new();
        ChannelFriendSocketClient.PopulateFindChannelFriendByPhone(req, account, "0901 234 567");
        using FindChannelFriendByPhone copy = FindChannelFriendByPhone.Deserialize(req.Serialize());
        Assert.Equal(account, copy.ChannelAccountId);
        Assert.Equal("0901 234 567", copy.Phone);
    }

    [Fact]
    public void PopulateSendChannelFriendRequest_RoundTripsLookupAndGreeting()
    {
        Guid account = Guid.CreateVersion7();
        Guid lookup = Guid.CreateVersion7();
        using SendChannelFriendRequest req = new();
        ChannelFriendSocketClient.PopulateSendChannelFriendRequest(req, account, lookup, "Xin chào");
        using SendChannelFriendRequest copy = SendChannelFriendRequest.Deserialize(req.Serialize());
        Assert.Equal(account, copy.ChannelAccountId);
        Assert.Equal(lookup, copy.LookupRequestId);
        Assert.Equal("Xin chào", copy.Greeting);
    }

    [Fact]
    public void PopulateSendChannelFriendRequest_NullGreetingBecomesEmpty()
    {
        using SendChannelFriendRequest req = new();
        ChannelFriendSocketClient.PopulateSendChannelFriendRequest(req, Guid.CreateVersion7(), Guid.CreateVersion7(), null!);
        Assert.Equal(string.Empty, req.Greeting);
    }

    [Fact]
    public void PopulateUndoChannelFriendRequest_RoundTripsAccountAndSendRequestId()
    {
        Guid account = Guid.CreateVersion7();
        Guid send = Guid.CreateVersion7();
        using UndoChannelFriendRequest req = new();
        ChannelFriendSocketClient.PopulateUndoChannelFriendRequest(req, account, send);
        using UndoChannelFriendRequest copy = UndoChannelFriendRequest.Deserialize(req.Serialize());
        Assert.Equal(account, copy.ChannelAccountId);
        Assert.Equal(send, copy.SendRequestId);
    }

    [Fact]
    public void PopulateGetChannelFriendRequest_RoundTripsRequestId()
    {
        Guid id = Guid.CreateVersion7();
        using GetChannelFriendRequest req = new();
        ChannelFriendSocketClient.PopulateGetChannelFriendRequest(req, id);
        using GetChannelFriendRequest copy = GetChannelFriendRequest.Deserialize(req.Serialize());
        Assert.Equal(id, copy.RequestId);
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    public void CopyStarted_MapsStatusRefusalAndRequestId(ChannelFriendRequestRefusal refusal)
    {
        Guid id = Guid.CreateVersion7();
        using ChannelFriendRequestStartedReply reply = new() { Status = OpStatus.RateLimited, Refusal = refusal, RequestId = id };
        ChannelFriendRequestStartOutcome outcome = ChannelFriendSocketClient.CopyChannelFriendStarted(reply);
        Assert.Equal(new ChannelFriendRequestStartOutcome(OpStatus.RateLimited, refusal, id), outcome);
    }

    [Theory]
    [MemberData(nameof(Statuses))]
    public void CopyPoll_MapsStatusRequestStatusDisplayNameAndErrorCode(ChannelFriendRequestStatus status)
    {
        using GetChannelFriendRequestReply reply = new() { Status = OpStatus.Ok, RequestStatus = status, DisplayName = "An", ErrorCode = "expired" };
        ChannelFriendRequestPollOutcome outcome = ChannelFriendSocketClient.CopyChannelFriendPoll(reply);
        Assert.Equal(new ChannelFriendRequestPollOutcome(OpStatus.Ok, status, "An", "expired"), outcome);
    }
}
