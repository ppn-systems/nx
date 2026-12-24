// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Contacts;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Timeline;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>Direct tests of <see cref="ConversationHistorySessionService"/>.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
[SuppressMessage("Reliability", "CA2012:Use ValueTasks correctly", Justification = "NSubstitute arranges Task-returning calls.")]
public sealed class ConversationHistorySessionServiceTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e701");
    private static readonly Guid s_command = Guid.Parse("01930000-0000-7000-8000-00000000e7c1");

    [Fact]
    public async Task StoredRows_AreMappedAscending_KeepNegativeSeq_AndPersistedToTheLocalStore()
    {
        Fixture f = Fixture.Create();
        f.Arrange(Outcome(ConversationHistoryLoadState.Messages, Guid.Empty, Snap(-1), Snap(-3), Snap(-2)));

        ConversationHistoryPage page = await f.Service.LoadOlderAsync(s_room, 1, 50, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, page.Status);
        Assert.Equal(ConversationHistoryLoadState.Messages, page.State);
        Assert.Equal([-3L, -2L, -1L], page.Messages.Select(static m => m.RoomSeq));
        Assert.True(page.Finished.IsCompleted);
        IReadOnlyList<ChatMessageItem> stored = await f.Store.LoadMessagesAsync(s_room, 50, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal([-3L, -2L, -1L], stored.Select(static m => m.RoomSeq));
    }

    [Fact]
    public async Task FetchingWithCommandId_FinishedCompletesOnTheFinishEvent_Loaded()
    {
        Fixture f = Fixture.Create();
        f.Arrange(Outcome(ConversationHistoryLoadState.Fetching, s_command));

        ConversationHistoryPage page = await f.Service.LoadOlderAsync(s_room, 1, 50, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(ConversationHistoryLoadState.Fetching, page.State);
        Assert.False(page.Finished.IsCompleted);
        f.Service.OnFinished(new ConversationHistoryFetchFinishedSnapshot(s_command, ConversationHistoryFetchOutcome.Loaded));
        Assert.Equal(ConversationHistoryFetchOutcome.Loaded, await page.Finished.ConfigureAwait(true));
    }

    [Fact]
    public async Task FinishEventThatArrivesBeforeTheReply_IsMatchedFromTheBuffer()
    {
        Fixture f = Fixture.Create();
        f.Service.OnFinished(new ConversationHistoryFetchFinishedSnapshot(s_command, ConversationHistoryFetchOutcome.Exhausted));
        f.Arrange(Outcome(ConversationHistoryLoadState.Fetching, s_command));

        ConversationHistoryPage page = await f.Service.LoadOlderAsync(s_room, 1, 50, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(ConversationHistoryFetchOutcome.Exhausted, await page.Finished.ConfigureAwait(true));
    }

    [Fact]
    public async Task FetchingWithEmptyCommandId_AndNothingInFlight_FinishesThrottledWithoutWaiting()
    {
        Fixture f = Fixture.Create();
        f.Arrange(Outcome(ConversationHistoryLoadState.Fetching, Guid.Empty));

        ConversationHistoryPage page = await f.Service.LoadOlderAsync(s_room, 1, 50, CancellationToken.None).ConfigureAwait(true);

        Assert.True(page.Finished.IsCompleted);
        Assert.Equal(ConversationHistoryFetchOutcome.Throttled, await page.Finished.ConfigureAwait(true));
    }

    [Fact]
    public async Task FetchingWithEmptyCommandId_WhileOurOwnFetchIsInFlight_SharesTheSameFinishedTask()
    {
        Fixture f = Fixture.Create();
        f.Arrange(Outcome(ConversationHistoryLoadState.Fetching, s_command));
        ConversationHistoryPage first = await f.Service.LoadOlderAsync(s_room, 1, 50, CancellationToken.None).ConfigureAwait(true);
        f.Arrange(Outcome(ConversationHistoryLoadState.Fetching, Guid.Empty));

        ConversationHistoryPage second = await f.Service.LoadOlderAsync(s_room, 1, 50, CancellationToken.None).ConfigureAwait(true);

        Assert.Same(first.Finished, second.Finished);
        f.Service.OnFinished(new ConversationHistoryFetchFinishedSnapshot(s_command, ConversationHistoryFetchOutcome.Failed));
        Assert.Equal(ConversationHistoryFetchOutcome.Failed, await second.Finished.ConfigureAwait(true));
    }

    [Fact]
    public async Task FinishEventFromAnotherThread_WhileTheFetchIsTracked_NeverDeadlocks()
    {
        for (int i = 0; i < 200; i++)
        {
            Fixture f = Fixture.Create();
            f.Arrange(Outcome(ConversationHistoryLoadState.Fetching, s_command));
            Task finisher = Task.Run(() => f.Service.OnFinished(new ConversationHistoryFetchFinishedSnapshot(s_command, ConversationHistoryFetchOutcome.Loaded)));

            ConversationHistoryPage page = await f.Service.LoadOlderAsync(s_room, 1, 50, CancellationToken.None).ConfigureAwait(true);
            await finisher.ConfigureAwait(true);

            Assert.Equal(ConversationHistoryFetchOutcome.Loaded, await page.Finished.ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task EarlyFinishEvent_LeavesNothingInFlight_SoALaterEmptyCommandFetchingIsThrottled()
    {
        Fixture f = Fixture.Create();
        f.Service.OnFinished(new ConversationHistoryFetchFinishedSnapshot(s_command, ConversationHistoryFetchOutcome.Loaded));
        f.Arrange(Outcome(ConversationHistoryLoadState.Fetching, s_command));
        ConversationHistoryPage first = await f.Service.LoadOlderAsync(s_room, 1, 50, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(ConversationHistoryFetchOutcome.Loaded, await first.Finished.ConfigureAwait(true));
        f.Arrange(Outcome(ConversationHistoryLoadState.Fetching, Guid.Empty));

        ConversationHistoryPage second = await f.Service.LoadOlderAsync(s_room, 1, 50, CancellationToken.None).ConfigureAwait(true);

        Assert.True(second.Finished.IsCompleted);
        Assert.Equal(ConversationHistoryFetchOutcome.Throttled, await second.Finished.ConfigureAwait(true));
    }

    [Fact]
    public async Task NoFinishEventWithinSixtySeconds_FinishesFailed()
    {
        Fixture f = Fixture.Create();
        f.Arrange(Outcome(ConversationHistoryLoadState.Fetching, s_command));
        ConversationHistoryPage page = await f.Service.LoadOlderAsync(s_room, 1, 50, CancellationToken.None).ConfigureAwait(true);

        f.Time.Advance(ConversationHistorySessionService.FinishTimeout - TimeSpan.FromSeconds(1));
        Assert.False(page.Finished.IsCompleted);
        f.Time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(ConversationHistoryFetchOutcome.Failed, await page.Finished.ConfigureAwait(true));
    }

    [Theory]
    [InlineData(ConversationHistoryLoadState.Throttled, ConversationHistoryFetchOutcome.Throttled)]
    [InlineData(ConversationHistoryLoadState.Unavailable, ConversationHistoryFetchOutcome.Failed)]
    public async Task ThrottledAndUnavailableStates_FinishImmediately(ConversationHistoryLoadState state, ConversationHistoryFetchOutcome expected)
    {
        Fixture f = Fixture.Create();
        f.Arrange(Outcome(state, Guid.Empty));

        ConversationHistoryPage page = await f.Service.LoadOlderAsync(s_room, 1, 50, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(state, page.State);
        Assert.Empty(page.Messages);
        Assert.True(page.Finished.IsCompleted);
        Assert.Equal(expected, await page.Finished.ConfigureAwait(true));
    }

    [Theory]
    [InlineData(ChannelKind.FacebookPage, false, true)]
    [InlineData(ChannelKind.ZaloPersonal, true, true)]
    public async Task OverseenRoom_IsRefusedWithoutAnyPacket(ChannelKind kind, bool group, bool oversee)
    {
        Fixture f = Fixture.Create(kind, group, oversee);

        ConversationHistoryPage page = await f.Service.LoadOlderAsync(s_room, 1, 50, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, page.Status);
        Assert.Equal(ConversationHistoryFetchOutcome.Failed, await page.Finished.ConfigureAwait(true));
        _ = await f.Socket.ChannelMessages.DidNotReceive().LoadOlderConversationHistoryAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(ChannelKind.FacebookPage)]
    [InlineData(ChannelKind.ZaloPersonal)]
    public async Task RoomWithoutHistoryPagingCapability_AsksTheServerForItsStoredRows(ChannelKind kind)
    {
        Fixture f = Fixture.Create(kind, group: false);
        f.Arrange(Outcome(ConversationHistoryLoadState.Unavailable, Guid.Empty));

        ConversationHistoryPage page = await f.Service.LoadOlderAsync(s_room, 1, 50, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, page.Status);
        _ = await f.Socket.ChannelMessages.Received(1).LoadOlderConversationHistoryAsync(s_room, 1, 50, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task UnknownRoomAndBadLimit_AreRefusedWithoutAnyPacket()
    {
        Fixture f = Fixture.Create();

        ConversationHistoryPage unknown = await f.Service.LoadOlderAsync(Guid.CreateVersion7(), 1, 50, CancellationToken.None).ConfigureAwait(true);
        ConversationHistoryPage badLimit = await f.Service.LoadOlderAsync(s_room, 1, 0, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, unknown.Status);
        Assert.Equal(OpStatus.Invalid, badLimit.Status);
        _ = await f.Socket.ChannelMessages.DidNotReceive().LoadOlderConversationHistoryAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task SocketException_BecomesFault_NotAnException()
    {
        Fixture f = Fixture.Create();
        _ = f.Socket.ChannelMessages.LoadOlderConversationHistoryAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns<Task<ConversationHistoryOutcome>>(_ => throw new TimeoutException("slow"));

        ConversationHistoryPage page = await f.Service.LoadOlderAsync(s_room, 1, 50, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Fault, page.Status);
        Assert.Empty(page.Messages);
        Assert.Equal(ConversationHistoryFetchOutcome.Failed, await page.Finished.ConfigureAwait(true));
    }

    [Fact]
    public async Task BufferIsBounded_AtSixteenFinishes()
    {
        Fixture f = Fixture.Create();
        List<Guid> commands = [.. Enumerable.Range(0, ConversationHistorySessionService.MaxBufferedFinishes + 1).Select(static i => Guid.Parse($"01930000-0000-7000-8000-{i + 1:x12}"))];
        foreach (Guid command in commands)
        {
            f.Service.OnFinished(new ConversationHistoryFetchFinishedSnapshot(command, ConversationHistoryFetchOutcome.Loaded));
        }

        // The oldest finish was dropped, so its reply waits for a push that never comes; the newest is still matched.
        f.Arrange(Outcome(ConversationHistoryLoadState.Fetching, commands[0]));
        ConversationHistoryPage oldest = await f.Service.LoadOlderAsync(s_room, 1, 50, CancellationToken.None).ConfigureAwait(true);
        Assert.False(oldest.Finished.IsCompleted);

        f.Arrange(Outcome(ConversationHistoryLoadState.Fetching, commands[^1]));
        ConversationHistoryPage newest = await f.Service.LoadOlderAsync(s_room, 1, 50, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(ConversationHistoryFetchOutcome.Loaded, await newest.Finished.ConfigureAwait(true));
    }

    private static ChannelMessageSnapshot Snap(long seq)
        => new(
            Guid.Parse($"01930000-0000-7000-8000-{seq + 5000:x12}"),
            s_room,
            seq,
            MessageDirection.Inbound,
            Guid.Empty,
            Guid.Empty,
            "m" + seq,
            Guid.Empty,
            string.Empty,
            string.Empty,
            0,
            DeliveryState.None,
            1_700_000_000_000 + seq,
            Guid.Empty,
            false,
            Reaction.None,
            Reaction.None);

    private static ConversationHistoryOutcome Outcome(ConversationHistoryLoadState state, Guid commandId, params ChannelMessageSnapshot[] messages)
        => new(OpStatus.Ok, s_room, state, commandId, messages);

    private sealed class Fixture
    {
        private Fixture(ISocketSession socket, FakeTimeProvider time, InMemoryLocalWorkspaceStore store, ConversationHistorySessionService service)
        {
            this.Socket = socket;
            this.Time = time;
            this.Store = store;
            this.Service = service;
        }

        public ISocketSession Socket { get; }

        public FakeTimeProvider Time { get; }

        public InMemoryLocalWorkspaceStore Store { get; }

        public ConversationHistorySessionService Service { get; }

        public static Fixture Create(ChannelKind kind = ChannelKind.ZaloPersonal, bool group = true, bool oversee = false)
        {
            InMemoryLocalWorkspaceStore store = new("0123456789abcdef");
            ChannelRoomStore rooms = new(store);
            _ = rooms.Restore(ChannelRoomStoreTests.Room(s_room) with { ExternalChannel = kind, IsGroup = group, IsOverseeReadOnly = oversee });
            ISocketSession socket = Substitute.For<ISocketSession>();
            FakeWorkspaceSessionState state = new();
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero));
            MemberDirectoryService directory = new(socket.Members, state);
            return new Fixture(socket, time, store, new ConversationHistorySessionService(socket.ChannelMessages, rooms, directory, store, new LocalizationService(), state, time));
        }

        public void Arrange(ConversationHistoryOutcome outcome)
            => _ = this.Socket.ChannelMessages.LoadOlderConversationHistoryAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(outcome);
    }
}
