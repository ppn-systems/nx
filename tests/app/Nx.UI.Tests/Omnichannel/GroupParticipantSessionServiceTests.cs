// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>Direct tests of <see cref="GroupParticipantSessionService"/>.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class GroupParticipantSessionServiceTests
{
    private static readonly Guid s_conversation = Guid.Parse("01930000-0000-7000-8000-00000000f401");

    [Fact]
    public async Task Get_Ok_MapsItemsAndCounts()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.GroupParticipants.GetGroupParticipantsAsync(s_conversation, Arg.Any<CancellationToken>())
            .Returns(new GroupParticipantsOutcome(
                OpStatus.Ok,
                s_conversation,
                42,
                true,
                [new GroupParticipantSnapshot("uid-1", "Lan", 1_000), new GroupParticipantSnapshot("uid-2", "Minh", 2_000)]));
        GroupParticipantSessionService service = new(socket.GroupParticipants);

        GroupParticipantList list = await service.GetAsync(s_conversation, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, list.Status);
        Assert.Equal(42, list.GroupMemberCount);
        Assert.True(list.Truncated);
        Assert.Equal(2, list.Items.Count);
        Assert.Equal(new GroupParticipantItem("uid-1", "Lan", DateTimeOffset.FromUnixTimeMilliseconds(1_000)), list.Items[0]);
        Assert.Equal("Minh", list.Items[1].DisplayName);
    }

    [Fact]
    public async Task Get_BlankNames_AreDropped()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.GroupParticipants.GetGroupParticipantsAsync(s_conversation, Arg.Any<CancellationToken>())
            .Returns(new GroupParticipantsOutcome(
                OpStatus.Ok,
                s_conversation,
                3,
                false,
                [new GroupParticipantSnapshot("uid-1", "  ", 1), new GroupParticipantSnapshot("uid-2", string.Empty, 2), new GroupParticipantSnapshot("uid-3", "Lan", 3)]));
        GroupParticipantSessionService service = new(socket.GroupParticipants);

        GroupParticipantList list = await service.GetAsync(s_conversation, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal("uid-3", Assert.Single(list.Items).ProviderUserId);
    }

    [Fact]
    public async Task Get_NonOkStatus_ReturnsStatusAndNoItems()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.GroupParticipants.GetGroupParticipantsAsync(s_conversation, Arg.Any<CancellationToken>())
            .Returns(new GroupParticipantsOutcome(
                OpStatus.NotFound,
                s_conversation,
                9,
                false,
                [new GroupParticipantSnapshot("uid-1", "Lan", 1)]));
        GroupParticipantSessionService service = new(socket.GroupParticipants);

        GroupParticipantList list = await service.GetAsync(s_conversation, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, list.Status);
        Assert.Empty(list.Items);
    }

    [Fact]
    public async Task Get_SocketThrows_ReturnsFault()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.GroupParticipants.GetGroupParticipantsAsync(s_conversation, Arg.Any<CancellationToken>())
            .Returns<Task<GroupParticipantsOutcome>>(static _ => throw new InvalidOperationException("boom"));
        GroupParticipantSessionService service = new(socket.GroupParticipants);

        GroupParticipantList list = await service.GetAsync(s_conversation, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Fault, list.Status);
        Assert.Empty(list.Items);
    }

    [Fact]
    public async Task Get_PassesTheConversationIdThrough()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.GroupParticipants.GetGroupParticipantsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new GroupParticipantsOutcome(OpStatus.Ok, s_conversation, 0, false, []));
        GroupParticipantSessionService service = new(socket.GroupParticipants);

        _ = await service.GetAsync(s_conversation, CancellationToken.None).ConfigureAwait(true);

        _ = await socket.GroupParticipants.Received(1).GetGroupParticipantsAsync(s_conversation, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }
}
