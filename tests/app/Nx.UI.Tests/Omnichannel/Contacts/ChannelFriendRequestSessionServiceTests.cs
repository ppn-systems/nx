// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Contacts;
using Nx.UI.Core.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Contacts;

/// <summary>Direct tests of <see cref="ChannelFriendRequestSessionService"/>.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class ChannelFriendRequestSessionServiceTests
{
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000f301");
    private static readonly Guid s_request = Guid.Parse("01930000-0000-7000-8000-00000000f302");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000f303");

    [Fact]
    public async Task FindByPhone_ForwardsArgumentsOnce_AndMapsEveryField()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.ChannelFriends.FindChannelFriendByPhoneAsync(s_account, "0901 234 567", Arg.Any<CancellationToken>())
            .Returns(new ChannelFriendRequestStartOutcome(OpStatus.RateLimited, ChannelFriendRequestRefusal.DailyCapReached, s_request));
        ChannelFriendRequestSessionService service = new(socket.ChannelFriends);

        ChannelFriendRequestStart result = await service.FindByPhoneAsync(s_account, "0901 234 567", CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(new ChannelFriendRequestStart(OpStatus.RateLimited, ChannelFriendRequestRefusal.DailyCapReached, s_request), result);
        _ = await socket.ChannelFriends.Received(1).FindChannelFriendByPhoneAsync(s_account, "0901 234 567", Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Send_ForwardsArgumentsOnce_AndMapsEveryField()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.ChannelFriends.SendChannelFriendRequestAsync(s_account, s_request, "Chào", Arg.Any<CancellationToken>())
            .Returns(new ChannelFriendRequestStartOutcome(OpStatus.Ok, ChannelFriendRequestRefusal.None, s_other));
        ChannelFriendRequestSessionService service = new(socket.ChannelFriends);

        ChannelFriendRequestStart result = await service.SendAsync(s_account, s_request, "Chào", CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(new ChannelFriendRequestStart(OpStatus.Ok, ChannelFriendRequestRefusal.None, s_other), result);
        _ = await socket.ChannelFriends.Received(1).SendChannelFriendRequestAsync(s_account, s_request, "Chào", Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Undo_ForwardsArgumentsOnce_AndMapsEveryField()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.ChannelFriends.UndoChannelFriendRequestAsync(s_account, s_request, Arg.Any<CancellationToken>())
            .Returns(new ChannelFriendRequestStartOutcome(OpStatus.NotFound, ChannelFriendRequestRefusal.UndoTargetMissing, Guid.Empty));
        ChannelFriendRequestSessionService service = new(socket.ChannelFriends);

        ChannelFriendRequestStart result = await service.UndoAsync(s_account, s_request, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(new ChannelFriendRequestStart(OpStatus.NotFound, ChannelFriendRequestRefusal.UndoTargetMissing, Guid.Empty), result);
        _ = await socket.ChannelFriends.Received(1).UndoChannelFriendRequestAsync(s_account, s_request, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Get_ForwardsRequestIdOnce_AndMapsEveryField()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.ChannelFriends.GetChannelFriendRequestAsync(s_request, Arg.Any<CancellationToken>())
            .Returns(new ChannelFriendRequestPollOutcome(OpStatus.Ok, ChannelFriendRequestStatus.Failed, "An", "expired"));
        ChannelFriendRequestSessionService service = new(socket.ChannelFriends);

        ChannelFriendRequestPoll result = await service.GetAsync(s_request, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(new ChannelFriendRequestPoll(OpStatus.Ok, ChannelFriendRequestStatus.Failed, "An", "expired"), result);
        _ = await socket.ChannelFriends.Received(1).GetChannelFriendRequestAsync(s_request, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task UnansweredCalls_AreFaults_SoTheDialogLeavesItsWaitingState()
    {
        IChannelFriendSocketClient socket = Substitute.For<IChannelFriendSocketClient>();
        _ = socket.FindChannelFriendByPhoneAsync(default, default!, default).ReturnsForAnyArgs(Task.FromException<ChannelFriendRequestStartOutcome>(new TimeoutException()));
        _ = socket.SendChannelFriendRequestAsync(default, default, default!, default).ReturnsForAnyArgs(Task.FromException<ChannelFriendRequestStartOutcome>(new TimeoutException()));
        _ = socket.UndoChannelFriendRequestAsync(default, default, default).ReturnsForAnyArgs(Task.FromException<ChannelFriendRequestStartOutcome>(new TimeoutException()));
        _ = socket.GetChannelFriendRequestAsync(default, default).ReturnsForAnyArgs(Task.FromException<ChannelFriendRequestPollOutcome>(new TimeoutException()));
        ChannelFriendRequestSessionService service = new(socket);

        Assert.Equal(OpStatus.Fault, (await service.FindByPhoneAsync(s_account, "0900000000").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Fault, (await service.SendAsync(s_account, s_request, "Chào").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Fault, (await service.UndoAsync(s_account, s_request).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Fault, (await service.GetAsync(s_request).ConfigureAwait(true)).Status);
    }

    [Fact]
    public void Service_HoldsNoState()
    {
        FieldInfo[] fields = [.. typeof(ChannelFriendRequestSessionService).GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)];
        FieldInfo only = Assert.Single(fields);
        Assert.Equal(typeof(IChannelFriendSocketClient), only.FieldType);
        Assert.False(only.IsStatic);
        Assert.True(fields.All(static f => f.IsInitOnly));
    }
}
