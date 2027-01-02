// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nalix.SDK.Options;
using Nalix.Abstractions.Networking.Protocols;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Session;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>The session reads a platform poll only when asked, waits a bounded time, and keeps the newer state.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold nothing; each store is disposed by its test.")]
public sealed class ChannelPollSessionServiceTests
{
    private const string ScopeKey = "0123456789abcdef";
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-0000000000e1");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-0000000000e2");
    private static readonly Guid s_command = Guid.Parse("01930000-0000-7000-8000-0000000000e3");

    private static ChannelPollSnapshot Poll(int version, bool outdated = false, params int[] counts)
        => new([.. counts.Select(static (c, i) => new ChannelPollOptionSnapshot($"Phương án {i}", c, false))], false, false, false, false, false, false, outdated, 0, 1_700_000_000_000, version);

    private static StoredMessage Held(ChannelPollSnapshot poll)
        => new(
            new ChatMessageItem
            {
                MessageId = s_message,
                RoomId = s_room,
                RoomSeq = 1,
                SenderId = Guid.Empty,
                SenderName = "A",
                Body = "Ăn gì?",
                ChannelPoll = ChannelPollSessionService.Map(poll),
                ChangeSeq = 7,
            },
            7);

    private static IChannelMessageSocketClient Socket(Guid command)
    {
        IChannelMessageSocketClient socket = Substitute.For<IChannelMessageSocketClient>();
        _ = socket.RefreshChannelPollAsync(s_room, s_message, Arg.Any<CancellationToken>())
            .Returns(new RefreshChannelPollOutcome(OpStatus.Ok, command, null));
        return socket;
    }

    private static ChannelPollSessionService Service(IChannelMessageSocketClient socket, LocalWorkspaceStore store, TimeProvider time)
        => new(socket, store, time, static () => true, static () => true, static _ => null);

    [Fact]
    public async Task APushedState_IsStored_WithoutMovingTheCursor_AndAnOlderOneIsNot()
    {
        LocalWorkspaceStore store = MemoryStore.Open(ScopeKey);
        await using (store.ConfigureAwait(true))
        {
            await store.UpsertMessagesAsync(s_room, [Held(Poll(2, false, 1, 0))]).ConfigureAwait(true);
            long cursor = await store.GetHighestModSeqAsync(s_room).ConfigureAwait(true);
            List<ChannelPollItem> changes = [];
            using SemaphoreSlim told = new(0);
            ChannelPollSessionService service = Service(Socket(Guid.Empty), store, TimeProvider.System);
            service.ChannelPollChanged += (_, _, poll) =>
            {
                changes.Add(poll);
                _ = told.Release();
            };

            // A push is stored behind the back of its caller: each is waited for before the next.
            foreach (ChannelPollSnapshot pushed in (ChannelPollSnapshot[])[Poll(3, false, 3, 2), Poll(1, false, 0, 1), Poll(3, true, 3, 2)])
            {
                service.OnChanged(new ChannelPollChangedSnapshot(s_room, s_message, pushed));
                Assert.True(await told.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true));
            }

            // A snapshot read before all this comes in late.
            await store.UpsertMessagesAsync(s_room, [Held(Poll(2, false, 1, 0))]).ConfigureAwait(true);

            ChannelPollItem held = Assert.Single(await store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true)).ChannelPoll!;
            Assert.Equal([3, 2], held.Options.Select(static o => o.Votes));
            Assert.True(held.IsOutdated);
            Assert.Equal(cursor, await store.GetHighestModSeqAsync(s_room).ConfigureAwait(true));
            Assert.Equal(3, changes.Count);
        }
    }

    [Fact]
    public async Task AConversationTakenAway_StoresNothing()
    {
        LocalWorkspaceStore inner = MemoryStore.Open(ScopeKey);
        await inner.UpsertMessagesAsync(s_room, [Held(Poll(2, false, 1, 0))]).ConfigureAwait(true);
        CustomerStoreGate gate = new(inner, ScopeKey, TimeProvider.System) { IsTaken = static id => id == s_room };
        await using (gate.ConfigureAwait(true))
        {
            await gate.UpdateChannelPollAsync(s_room, s_message, ChannelPollSessionService.Map(Poll(3, false, 3, 2))).ConfigureAwait(true);

            Assert.Equal(2, Assert.Single(await inner.LoadMessagesAsync(s_room, 10).ConfigureAwait(true)).ChannelPoll!.Version);
        }
    }

    [Theory]
    [InlineData(OpStatus.Ok, ChannelPollActionStatus.Done, ChannelPollActResult.Done)]
    [InlineData(OpStatus.Ok, ChannelPollActionStatus.Unknown, ChannelPollActResult.Unknown)]
    [InlineData(OpStatus.NotFound, ChannelPollActionStatus.Pending, ChannelPollActResult.NotSent)]
    public async Task ALostReply_IsAskedAbout_AndTheVoteIsNotSentAgain(OpStatus found, ChannelPollActionStatus state, ChannelPollActResult expected)
    {
        LocalWorkspaceStore store = MemoryStore.Open(ScopeKey);
        await using (store.ConfigureAwait(true))
        {
            IChannelMessageSocketClient socket = Substitute.For<IChannelMessageSocketClient>();
            _ = socket.VoteChannelPollAsync(default, default, default, default, default!, default)
                .ReturnsForAnyArgs(Task.FromException<VoteChannelPollOutcome>(new TimeoutException()));
            _ = socket.GetChannelPollActionAsync(default, default).ReturnsForAnyArgs(new ChannelPollActionOutcome(found, state));
            ChannelPollSessionService service = Service(socket, store, new FakeTimeProvider());

            ChannelPollActResult result = await service.VoteChannelPollAsync(s_room, s_message, 1, [0], CancellationToken.None).ConfigureAwait(true);

            Assert.Equal(expected, result);
            _ = await socket.ReceivedWithAnyArgs(1).VoteChannelPollAsync(default, default, default, default, default!, default).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData("vote")]
    [InlineData("end")]
    [InlineData("create")]
    public async Task AnActTheServerRefusesToHear_IsNotSent_AndNothingIsAsked(string act)
    {
        LocalWorkspaceStore store = MemoryStore.Open(ScopeKey);
        await using (store.ConfigureAwait(true))
        {
            RequestRejectedException refusal = new(ProtocolReason.FORBIDDEN, ProtocolAdvice.NONE, 0x4112, 7, TimeSpan.Zero, 0);
            IChannelMessageSocketClient socket = Substitute.For<IChannelMessageSocketClient>();
            _ = socket.VoteChannelPollAsync(default, default, default, default, default!, default).ThrowsAsyncForAnyArgs(refusal);
            _ = socket.EndChannelPollAsync(default, default, default, default).ThrowsAsyncForAnyArgs(refusal);
            _ = socket.CreateChannelPollAsync(default, default, default!, default!, default, default, default).ThrowsAsyncForAnyArgs(refusal);
            ChannelPollSessionService service = Service(socket, store, new FakeTimeProvider());

            ChannelPollActResult result = act switch
            {
                "vote" => await service.VoteChannelPollAsync(s_room, s_message, 1, [0], CancellationToken.None).ConfigureAwait(true),
                "end" => await service.EndChannelPollAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true),
                _ => await service.CreateChannelPollAsync(s_room, new NewChannelPoll("Ăn gì?", ["Phở", "Bún"], false, false), CancellationToken.None).ConfigureAwait(true),
            };

            Assert.Equal(ChannelPollActResult.NotSent, result);
            _ = await socket.DidNotReceiveWithAnyArgs().GetChannelPollActionAsync(default, default).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task WithoutAFinishPush_TheReadFailsAfter75Seconds()
    {
        FakeTimeProvider time = new();
        LocalWorkspaceStore store = MemoryStore.Open(ScopeKey);
        await using (store.ConfigureAwait(true))
        {
            ChannelPollSessionService service = Service(Socket(s_command), store, time);

            ChannelPollRefresh answer = await service.RefreshChannelPollAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true);
            time.Advance(TimeSpan.FromSeconds(74));
            Assert.False(answer.Finished!.IsCompleted);
            time.Advance(TimeSpan.FromSeconds(1));

            Assert.False(await answer.Finished.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true));
        }
    }

    [Theory]
    [InlineData(false, ChannelPollReadOutcome.Ok)]
    [InlineData(true, ChannelPollReadOutcome.Ok)]
    [InlineData(false, ChannelPollReadOutcome.Failed)]
    [InlineData(false, ChannelPollReadOutcome.Throttled)]
    public async Task TheFinishPush_EndsTheRead_AlsoWhenItOvertakesTheReply(bool early, ChannelPollReadOutcome outcome)
    {
        LocalWorkspaceStore store = MemoryStore.Open(ScopeKey);
        await using (store.ConfigureAwait(true))
        {
            ChannelPollSessionService service = Service(Socket(s_command), store, new FakeTimeProvider());
            if (early)
            {
                service.OnFinished(new ChannelPollReadFinishedSnapshot(s_command, outcome));
            }

            ChannelPollRefresh answer = await service.RefreshChannelPollAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true);
            if (!early)
            {
                service.OnFinished(new ChannelPollReadFinishedSnapshot(s_command, outcome));
            }

            Assert.Equal(outcome == ChannelPollReadOutcome.Ok, await answer.Finished!.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true));
        }
    }
}
