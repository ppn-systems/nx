// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using NSubstitute.ExceptionExtensions;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>Direct tests of <see cref="ChannelReactionSessionService"/>.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
public sealed class ChannelReactionSessionServiceTests
{
    private const string Thumb = "\U0001F44D";
    private const string Heart = "\u2764\uFE0F";
    private const string Wow = "\U0001F62E";
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e201");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-00000000e401");

    [Theory]
    [InlineData(Reaction.Like, Thumb)]
    [InlineData(Reaction.Heart, Heart)]
    [InlineData(Reaction.Haha, "\U0001F606")]
    [InlineData(Reaction.Wow, Wow)]
    [InlineData(Reaction.Cry, "\U0001F62D")]
    [InlineData(Reaction.Angry, "\U0001F621")]
    public async Task Toggle_EachOfSixKinds_CallsSetChannelMessageReactionWithMatchingEnum(Reaction expected, string emoji)
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        _ = f.Socket.SetChannelMessageReactionAsync(s_room, s_message, expected, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

        IReadOnlyList<ReactionSummaryItem> result = (await f.Service.ToggleAsync(s_room, s_message, emoji, CancellationToken.None).ConfigureAwait(true)).Reactions;

        _ = await f.Socket.Received(1).SetChannelMessageReactionAsync(s_room, s_message, expected, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(new ReactionSummaryItem(emoji, 1, true), Assert.Single(result));
    }

    [Fact]
    public async Task Toggle_OkReplacesOwnReaction_KeepsCustomerChip_AndPersists()
    {
        Fixture f = await Fixture.CreateAsync([new ReactionSummaryItem(Wow, 1, false), new ReactionSummaryItem(Thumb, 1, true)]).ConfigureAwait(true);
        _ = f.Socket.SetChannelMessageReactionAsync(s_room, s_message, Reaction.Heart, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

        IReadOnlyList<ReactionSummaryItem> result = (await f.Service.ToggleAsync(s_room, s_message, Heart, CancellationToken.None).ConfigureAwait(true)).Reactions;

        ReactionChips.AssertSame([new ReactionSummaryItem(Wow, 1, false), new ReactionSummaryItem(Heart, 1, true)], result);
        IReadOnlyList<ChatMessageItem> stored = await f.Store.LoadMessagesAsync(s_room, 50).ConfigureAwait(true);
        ReactionChips.AssertSame(result, Assert.Single(stored).Reactions);
    }

    [Fact]
    public async Task Toggle_SameReactionAgain_SendsNothing()
    {
        Fixture f = await Fixture.CreateAsync([new ReactionSummaryItem(Thumb, 1, true)]).ConfigureAwait(true);

        IReadOnlyList<ReactionSummaryItem> result = (await f.Service.ToggleAsync(s_room, s_message, Thumb, CancellationToken.None).ConfigureAwait(true)).Reactions;

        ReactionChips.AssertSame([new ReactionSummaryItem(Thumb, 1, true)], result);
        await f.AssertNothingSentAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task Toggle_Unavailable_FlagsRoomAndKeepsReactions()
    {
        Fixture f = await Fixture.CreateAsync([new ReactionSummaryItem(Wow, 1, false)]).ConfigureAwait(true);
        _ = f.Socket.SetChannelMessageReactionAsync(s_room, s_message, Reaction.Heart, Arg.Any<CancellationToken>()).Returns(OpStatus.Unavailable);
        List<ConversationRoomItem> raised = [];
        f.Rooms.RoomChanged += raised.Add;

        IReadOnlyList<ReactionSummaryItem> result = (await f.Service.ToggleAsync(s_room, s_message, Heart, CancellationToken.None).ConfigureAwait(true)).Reactions;

        ReactionChips.AssertSame([new ReactionSummaryItem(Wow, 1, false)], result);
        Assert.True(f.Rooms[s_room].IsExternalSendUnavailable);
        Assert.True(Assert.Single(raised).IsExternalSendUnavailable);
    }

    [Fact]
    public async Task Toggle_AccountAlreadyUnavailable_SendsNothing()
    {
        Fixture f = await Fixture.CreateAsync(room: Fixture.ZaloRoom() with { IsExternalSendUnavailable = true }).ConfigureAwait(true);

        _ = await f.Service.ToggleAsync(s_room, s_message, Heart, CancellationToken.None).ConfigureAwait(true);

        await f.AssertNothingSentAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task Toggle_MessengerRoom_SendsNothing()
    {
        Fixture f = await Fixture.CreateAsync(room: Fixture.ZaloRoom() with { ExternalChannel = ChannelKind.FacebookPage }).ConfigureAwait(true);

        _ = await f.Service.ToggleAsync(s_room, s_message, Heart, CancellationToken.None).ConfigureAwait(true);

        await f.AssertNothingSentAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task Toggle_InternalRoom_ReturnsEmptyAndSendsNothing()
    {
        Fixture f = await Fixture.CreateAsync(registerRoom: false).ConfigureAwait(true);

        IReadOnlyList<ReactionSummaryItem> result = (await f.Service.ToggleAsync(s_room, s_message, Thumb, CancellationToken.None).ConfigureAwait(true)).Reactions;

        Assert.Empty(result);
        await f.AssertNothingSentAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task Toggle_FailedMessage_SendsNothing()
    {
        Fixture f = await Fixture.CreateAsync(state: MessageDeliveryState.Failed).ConfigureAwait(true);

        _ = await f.Service.ToggleAsync(s_room, s_message, Heart, CancellationToken.None).ConfigureAwait(true);

        await f.AssertNothingSentAsync().ConfigureAwait(true);
    }

    [Theory]
    [InlineData(OpStatus.Forbidden)]
    public async Task Toggle_ServerErrorStatus_ReturnsUnchangedList(OpStatus status)
    {
        Fixture f = await Fixture.CreateAsync([new ReactionSummaryItem(Wow, 1, false)]).ConfigureAwait(true);
        _ = f.Socket.SetChannelMessageReactionAsync(s_room, s_message, Reaction.Heart, Arg.Any<CancellationToken>()).Returns(status);

        IReadOnlyList<ReactionSummaryItem> result = (await f.Service.ToggleAsync(s_room, s_message, Heart, CancellationToken.None).ConfigureAwait(true)).Reactions;

        ReactionChips.AssertSame([new ReactionSummaryItem(Wow, 1, false)], result);
        Assert.False(f.Rooms[s_room].IsExternalSendUnavailable);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARejectedReaction_IsARefusal_AndAnUnansweredOneThrows(bool timesOut)
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        Exception failure = timesOut
            ? new TimeoutException()
            : new RequestRejectedException(ProtocolReason.FORBIDDEN, ProtocolAdvice.NONE, 0x2010, 7, TimeSpan.Zero, 0);
        _ = f.Socket.SetChannelMessageReactionAsync(default, default, default, default).ThrowsAsyncForAnyArgs(failure);
        Task<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)> Toggle()
            => f.Service.ToggleAsync(s_room, s_message, Heart, CancellationToken.None);

        if (timesOut)
        {
            _ = await Assert.ThrowsAsync<TimeoutException>(Toggle).ConfigureAwait(true);
        }
        else
        {
            Assert.Equal(OpStatus.Forbidden, (await Toggle().ConfigureAwait(true)).Status);
        }
    }

    private sealed class Fixture
    {
        private Fixture(IChannelMessageSocketClient socket, ChannelRoomStore rooms, LocalWorkspaceStore store)
        {
            this.Socket = socket;
            this.Rooms = rooms;
            this.Store = store;
            this.Service = new ChannelReactionSessionService(socket, rooms, store, 50);
        }

        public IChannelMessageSocketClient Socket { get; }

        public ChannelRoomStore Rooms { get; }

        public LocalWorkspaceStore Store { get; }

        public ChannelReactionSessionService Service { get; }

        public static ConversationRoomItem ZaloRoom()
            => ChannelRoomStoreTests.Room(s_room) with { ExternalChannel = ChannelKind.ZaloPersonal };

        public static async Task<Fixture> CreateAsync(
            IReadOnlyList<ReactionSummaryItem>? reactions = null,
            ConversationRoomItem? room = null,
            bool registerRoom = true,
            MessageDeliveryState state = MessageDeliveryState.Sent)
        {
            LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
            ChannelRoomStore rooms = new(store);
            if (registerRoom)
            {
                _ = rooms.Restore(room ?? ZaloRoom());
            }

            ChatMessageItem message = new()
            {
                MessageId = s_message,
                RoomId = s_room,
                RoomSeq = 1,
                SenderId = Guid.NewGuid(),
                SenderName = "Lan",
                Body = "xin chào",
                DeliveryState = state,
                CreatedAtUtc = new DateTimeOffset(2026, 12, 19, 1, 0, 0, TimeSpan.Zero),
                Reactions = reactions ?? [],
            };
            await store.UpsertMessagesAsync(s_room, [new StoredMessage(message, 0)]).ConfigureAwait(false);
            return new Fixture(Substitute.For<IChannelMessageSocketClient>(), rooms, store);
        }

        public async Task AssertNothingSentAsync()
            => _ = await this.Socket.DidNotReceiveWithAnyArgs().SetChannelMessageReactionAsync(default, default, default, default).ConfigureAwait(false);
    }
}
