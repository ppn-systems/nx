// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>Direct tests of <see cref="ChannelRecallSessionService"/>.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
public sealed class ChannelRecallSessionServiceTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e201");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-00000000e401");

    [Fact]
    public async Task Recall_OnZaloRoom_SendsOnePacket_AndConfirmsOnRecalledPush()
    {
        Fixture f = Fixture.Create();
        _ = f.Socket.RecallChannelMessageAsync(s_room, s_message, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

        ChannelRecallResult result = await f.Service.RecallAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        _ = await f.Socket.Received(1).RecallChannelMessageAsync(s_room, s_message, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.False(result.Confirmed.IsCompleted);
        f.Service.OnChannelMessage(s_message, true);
        Assert.True(await result.Confirmed.ConfigureAwait(true));
    }

    [Fact]
    public async Task SecondRecall_WhilePending_SendsNothing_ReturnsConflict()
    {
        Fixture f = Fixture.Create();
        _ = f.Socket.RecallChannelMessageAsync(s_room, s_message, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

        ChannelRecallResult first = await f.Service.RecallAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true);
        ChannelRecallResult second = await f.Service.RecallAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, first.Status);
        Assert.Equal(OpStatus.Conflict, second.Status);
        _ = await f.Socket.Received(1).RecallChannelMessageAsync(s_room, s_message, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        f.Service.OnChannelMessage(s_message, true);
        Assert.True(await first.Confirmed.ConfigureAwait(true));
        ChannelRecallResult third = await f.Service.RecallAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, third.Status);
        _ = await f.Socket.Received(2).RecallChannelMessageAsync(s_room, s_message, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Recall_WithoutPush_ConfirmsFalseAfterWindow()
    {
        Fixture f = Fixture.Create();
        _ = f.Socket.RecallChannelMessageAsync(s_room, s_message, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

        ChannelRecallResult result = await f.Service.RecallAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true);
        Assert.False(result.Confirmed.IsCompleted);
        f.Time.Advance(ChannelRecallSessionService.ConfirmationWindow);

        Assert.False(await result.Confirmed.ConfigureAwait(true));
    }

    [Fact]
    public async Task Recall_PushBeforeReply_IsStillConfirmed()
    {
        Fixture f = Fixture.Create();
        _ = f.Socket.RecallChannelMessageAsync(s_room, s_message, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            f.Service.OnChannelMessage(s_message, true);
            return Task.FromResult(OpStatus.Ok);
        });

        ChannelRecallResult result = await f.Service.RecallAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true);

        Assert.True(await result.Confirmed.ConfigureAwait(true));
    }

    [Fact]
    public async Task Recall_FacebookRoom_Refused_NoPacket()
    {
        Fixture f = Fixture.Create(ChannelKind.FacebookPage);

        ChannelRecallResult result = await f.Service.RecallAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.False(await result.Confirmed.ConfigureAwait(true));
        _ = await f.Socket.DidNotReceiveWithAnyArgs().RecallChannelMessageAsync(default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Recall_OnUnknownRoomOrOverseeRoom_IsInvalid_AndSendsNothing()
    {
        Fixture unknown = Fixture.Create(register: false);
        Fixture oversee = Fixture.Create(oversee: true);

        ChannelRecallResult a = await unknown.Service.RecallAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true);
        ChannelRecallResult b = await oversee.Service.RecallAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, a.Status);
        Assert.Equal(OpStatus.Invalid, b.Status);
        _ = await unknown.Socket.DidNotReceiveWithAnyArgs().RecallChannelMessageAsync(default, default, default).ConfigureAwait(true);
        _ = await oversee.Socket.DidNotReceiveWithAnyArgs().RecallChannelMessageAsync(default, default, default).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(OpStatus.Forbidden)]
    [InlineData(OpStatus.Conflict)]
    [InlineData(OpStatus.Invalid)]
    [InlineData(OpStatus.Unavailable)]
    [InlineData(OpStatus.NotFound)]
    public async Task Recall_NonOkStatus_ReturnsStatus_AndConfirmedFalse(OpStatus status)
    {
        Fixture f = Fixture.Create();
        _ = f.Socket.RecallChannelMessageAsync(s_room, s_message, Arg.Any<CancellationToken>()).Returns(status);

        ChannelRecallResult result = await f.Service.RecallAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(status, result.Status);
        Assert.False(await result.Confirmed.ConfigureAwait(true));
    }

    [Fact]
    public async Task Recall_SocketTimeout_Throws_AndTheMessageCanBeRecalledAgain()
    {
        Fixture f = Fixture.Create();
        TimeoutException timeout = new("slow");
        _ = f.Socket.RecallChannelMessageAsync(s_room, s_message, Arg.Any<CancellationToken>()).Returns<Task<OpStatus>>(_ => throw timeout);

        _ = await Assert.ThrowsAsync<TimeoutException>(() => f.Service.RecallAsync(s_room, s_message, CancellationToken.None)).ConfigureAwait(true);

        _ = f.Socket.RecallChannelMessageAsync(s_room, s_message, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        ChannelRecallResult again = await f.Service.RecallAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, again.Status);
    }

    [Fact]
    public async Task OnChannelMessage_NotRecalled_DoesNotConfirm()
    {
        Fixture f = Fixture.Create();
        _ = f.Socket.RecallChannelMessageAsync(s_room, s_message, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

        ChannelRecallResult result = await f.Service.RecallAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true);
        f.Service.OnChannelMessage(s_message, false);

        Assert.False(result.Confirmed.IsCompleted);
        f.Time.Advance(ChannelRecallSessionService.ConfirmationWindow);
        Assert.False(await result.Confirmed.ConfigureAwait(true));
    }

    private sealed class Fixture
    {
        private Fixture(IChannelMessageSocketClient socket, FakeTimeProvider time, ChannelRecallSessionService service)
        {
            this.Socket = socket;
            this.Time = time;
            this.Service = service;
        }

        public IChannelMessageSocketClient Socket { get; }

        public FakeTimeProvider Time { get; }

        public ChannelRecallSessionService Service { get; }

        public static Fixture Create(ChannelKind? kind = ChannelKind.ZaloPersonal, bool register = true, bool oversee = false)
        {
            InMemoryLocalWorkspaceStore store = new("0123456789abcdef");
            ChannelRoomStore rooms = new(store);
            if (register)
            {
                _ = rooms.Restore(ChannelRoomStoreTests.Room(s_room) with { ExternalChannel = kind, IsOverseeReadOnly = oversee });
            }

            IChannelMessageSocketClient socket = Substitute.For<IChannelMessageSocketClient>();
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 19, 13, 30, 0, TimeSpan.Zero));
            return new Fixture(socket, time, new ChannelRecallSessionService(socket, rooms, time));
        }
    }
}
