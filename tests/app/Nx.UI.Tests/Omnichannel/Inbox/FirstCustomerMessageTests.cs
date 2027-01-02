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
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Chat.Contacts;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Inbox;

/// <summary>
/// The server pushes a new customer's message before the conversation: it waits for the conversation and then comes as
/// any other push does.
/// </summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class FirstCustomerMessageTests
{
    private static readonly Guid s_customer = Guid.Parse("01930000-0000-7000-8000-00000000c101");

    [Fact]
    public async Task MessageThenConversation_IsReceivedOnceAfterTheConversation_AndCountsOnce()
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        SessionHarness h = Harness(store: store);
        await using (h.ConfigureAwait(true))
        {
            List<string> events = Watch(h);
            ChannelMessageSnapshot first = ChannelSnapshots.Msg(s_customer, 1);

            h.PushChannelMessage(first);
            Assert.Empty(events);
            h.PushConversation(ChannelSnapshots.Conv(s_customer, lastSeq: 1));

            Assert.Equal(["room 1", "message 1"], events);
            Assert.Equal(first.MessageId, Assert.Single(await store.LoadMessagesAsync(s_customer, 10).ConfigureAwait(true)).MessageId);
            Assert.Equal(1, Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).UnreadCount);

            // The conversation pushed again releases nothing twice.
            h.PushConversation(ChannelSnapshots.Conv(s_customer, lastSeq: 1));
            Assert.Equal(["room 1", "message 1", "room 1"], events);
        }
    }

    [Fact]
    public async Task MessageThenConversation_NotifiesOnce_AndShowsOneUnread()
    {
        SessionHarness h = Harness();
        await using (h.ConfigureAwait(true))
        {
            List<ArrivedMessage> notified = [];
            WorkspaceViewModel vm = new(
                h.Session,
                new FakeSynchronousUIDispatcher(),
                new LocalizationService(),
                new FakeFilePickerService(),
                onIncomingNotificationCandidate: notified.Add);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                ChannelMessageSnapshot first = ChannelSnapshots.Msg(s_customer, 1);

                h.PushChannelMessage(first);
                h.PushConversation(ChannelSnapshots.Conv(s_customer, lastSeq: 1));

                Assert.Equal(first.MessageId, Assert.Single(notified).MessageId);
                Assert.Equal(1, Assert.Single(vm.ConversationList.Conversations).UnreadCount);
            }
        }
    }

    [Fact]
    public async Task ConversationThenMessage_IsReceivedAtOnce()
    {
        SessionHarness h = Harness();
        await using (h.ConfigureAwait(true))
        {
            List<string> events = Watch(h);

            h.PushConversation(ChannelSnapshots.Conv(s_customer, lastSeq: 1));
            h.PushChannelMessage(ChannelSnapshots.Msg(s_customer, 1));

            Assert.Equal(["room 0", "message 1"], events);
        }
    }

    [Fact]
    public async Task TwoMessagesBeforeTheConversation_ComeInOrderOfSequence_AndOneSentTwiceOnce()
    {
        SessionHarness h = Harness();
        await using (h.ConfigureAwait(true))
        {
            List<string> events = Watch(h);
            ChannelMessageSnapshot second = ChannelSnapshots.Msg(s_customer, 2);

            h.PushChannelMessage(second);
            h.PushChannelMessage(ChannelSnapshots.Msg(s_customer, 1));
            h.PushChannelMessage(second);
            h.PushConversation(ChannelSnapshots.Conv(s_customer, lastSeq: 2));

            Assert.Equal(["room 2", "message 1", "message 2"], events);
        }
    }

    [Fact]
    public async Task RecalledWhileWaiting_IsStoredAsRecalledAndNotReceived()
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        SessionHarness h = Harness(store: store);
        await using (h.ConfigureAwait(true))
        {
            List<string> events = Watch(h);
            ChannelMessageSnapshot first = ChannelSnapshots.Msg(s_customer, 1) with { ModSeq = 1 };

            h.PushChannelMessage(first);
            h.PushChannelMessage(first with { IsRecalled = true, Body = string.Empty, ModSeq = 2 });
            h.PushConversation(ChannelSnapshots.Conv(s_customer, lastSeq: 1));

            Assert.Equal(["room 1"], events);
            Assert.True(Assert.Single(await store.LoadMessagesAsync(s_customer, 10).ConfigureAwait(true)).IsRecalled);
        }
    }

    [Theory]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public async Task AMessageThatWaitedLongerThanAMinute_IsStoredAndNotReceived(int seconds, bool received)
    {
        FakeTimeProvider time = new();
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        SessionHarness h = Harness(store, time);
        await using (h.ConfigureAwait(true))
        {
            List<string> events = Watch(h);

            h.PushChannelMessage(ChannelSnapshots.Msg(s_customer, 1));
            time.Advance(TimeSpan.FromSeconds(seconds));
            h.PushConversation(ChannelSnapshots.Conv(s_customer, lastSeq: 1));

            Assert.Equal(received ? ["room 1", "message 1"] : ["room 1"], events);
            _ = Assert.Single(await store.LoadMessagesAsync(s_customer, 10).ConfigureAwait(true));
        }
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("withheld")]
    [InlineData("signed out")]
    public async Task WhatWaits_IsForgotten(string reason)
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        SessionHarness h = Harness(store: store);
        await using (h.ConfigureAwait(true))
        {
            List<string> events = Watch(h);
            h.PushChannelMessage(ChannelSnapshots.Msg(s_customer, 1));

            switch (reason)
            {
                case "removed":
                    h.PushConversationRemoved(s_customer);
                    break;
                case "withheld":
                    h.PushMemberPermissions();
                    h.PushMemberPermissions(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
                    break;
                default:
                    await h.Session.SignOutAsync().ConfigureAwait(true);
                    break;
            }

            h.PushConversation(ChannelSnapshots.Conv(s_customer, lastSeq: 1));

            Assert.DoesNotContain(events, static e => e.StartsWith("message", StringComparison.Ordinal));
            Assert.Empty(await store.LoadMessagesAsync(s_customer, 10).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task AskingForTheConversation_ReleasesWhatWaits()
    {
        SessionHarness h = Harness();
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.Conversations.GetConversationAsync(s_customer, Arg.Any<CancellationToken>())
                .Returns(new GetConversationOutcome(OpStatus.Ok, ChannelSnapshots.Conv(s_customer, lastSeq: 1) with { UnreadCount = 1 }));
            List<string> events = Watch(h);
            h.PushChannelMessage(ChannelSnapshots.Msg(s_customer, 1));

            _ = await h.Session.CustomerConversations.MakeOmnichannelConversationKnownAsync(s_customer).ConfigureAwait(true);

            Assert.Equal(["room 1", "message 1"], events);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALoadOfTheList_AlsoOfTheStoredOne_ReleasesWhatWaits(bool offline)
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        SessionHarness h = Harness(store: store);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync().ConfigureAwait(true);
            List<string> events = Watch(h);
            h.PushChannelMessage(ChannelSnapshots.Msg(s_customer, 1));
            if (offline)
            {
                await store.UpsertRoomAsync(new ConversationRoomItem
                {
                    RoomId = s_customer,
                    Section = WorkspaceSection.Omnichannel,
                    Kind = ConversationKind.ExternalCustomer,
                    Title = "Khách",
                }).ConfigureAwait(true);
                _ = h.Socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
                    .Returns(new SyncConversationsOutcome(OpStatus.Unavailable, []));
            }
            else
            {
                _ = h.Socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
                    .Returns(new SyncConversationsOutcome(OpStatus.Ok, [ChannelSnapshots.Conv(s_customer, lastSeq: 1) with { UnreadCount = 1 }]));
            }

            _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);

            Assert.Equal(["room 1", "message 1"], events);
        }
    }

    [Fact]
    public async Task OnlyTheNewestFewMessagesOfAConversationWait()
    {
        SessionHarness h = Harness();
        await using (h.ConfigureAwait(true))
        {
            List<string> events = Watch(h);
            int pushed = WaitingChannelMessages.PerConversation + 2;
            for (long seq = 1; seq <= pushed; seq++)
            {
                h.PushChannelMessage(ChannelSnapshots.Msg(s_customer, seq));
            }

            h.PushConversation(ChannelSnapshots.Conv(s_customer, lastSeq: pushed));

            Assert.Equal(
                Enumerable.Range(3, WaitingChannelMessages.PerConversation).Select(static seq => $"message {seq}"),
                events.Skip(1));
        }
    }

    [Fact]
    public async Task OnlyFewConversationsWait_TheOneNotWrittenToForLongestGoesFirst()
    {
        SessionHarness h = Harness();
        await using (h.ConfigureAwait(true))
        {
            Guid[] rooms = [.. Enumerable.Range(0, WaitingChannelMessages.Conversations + 1).Select(static _ => Guid.CreateVersion7())];
            List<Guid> received = [];
            h.Session.MessageReceived += message => received.Add(message.RoomId);
            foreach (Guid room in rooms[..^1])
            {
                h.PushChannelMessage(ChannelSnapshots.Msg(room, 1));
            }

            // The first is written to again, so the second is the one that goes.
            h.PushChannelMessage(ChannelSnapshots.Msg(rooms[0], 2));
            h.PushChannelMessage(ChannelSnapshots.Msg(rooms[^1], 1));
            foreach (Guid room in rooms)
            {
                h.PushConversation(ChannelSnapshots.Conv(room, lastSeq: 2));
            }

            Assert.Equal([rooms[0], rooms[0], .. rooms[2..]], received);
        }
    }

    [Fact]
    public void AnOlderStateOfAWaitingMessage_ChangesNothing_AndARecallStays()
    {
        WaitingChannelMessages waiting = new(new FakeTimeProvider());
        ChannelMessageSnapshot first = ChannelSnapshots.Msg(s_customer, 1) with { ModSeq = 5 };
        waiting.Hold(first);

        Assert.True(waiting.TryMerge(first with { Body = "cũ", ModSeq = 4 }));
        Assert.True(waiting.TryMerge(first with { IsRecalled = true, ModSeq = 6 }));
        Assert.True(waiting.TryMerge(first with { Body = "muộn", ModSeq = 7 }));
        Assert.False(waiting.TryMerge(ChannelSnapshots.Msg(s_customer, 2)));

        WaitingChannelMessages.Released released = Assert.Single(waiting.Take(s_customer));
        Assert.Equal((true, true, 6L), (released.IsSilent, released.Message.IsRecalled, released.Message.ModSeq));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public async Task HistoryThatArrivesBeforeItsConversation_IsStoredAndNotReceived(long seq)
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync().ConfigureAwait(true);
            List<string> events = Watch(h);
            h.PushChannelMessage(ChannelSnapshots.Msg(s_customer, seq));
            _ = h.Socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new SyncConversationsOutcome(OpStatus.Ok, [ChannelSnapshots.Conv(s_customer, lastSeq: 1)]));

            _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);

            Assert.Equal(["room 0"], events);
            _ = Assert.Single(await store.LoadMessagesAsync(s_customer, 10).ConfigureAwait(true));
        }
    }

    [Fact]
    public void ARoomAddedBeforeTheHold_IsReportedKnown_AndNothingWaits()
    {
        ChannelRoomStore rooms = new(MemoryStore.Open("0123456789abcdef"));
        ChannelMessageSnapshot first = ChannelSnapshots.Msg(s_customer, 1);
        _ = rooms.Add(CustomerRoom(), rooms.RemovalMark);

        Assert.True(rooms.TryGetOrHold(first, countsAsUnread: true, out ConversationRoomItem? room));

        Assert.Equal(s_customer, room.RoomId);
        Assert.False(rooms.HasWaiting(s_customer));
    }

    [Fact]
    public void ARoomThatIsNotHeld_KeepsAndCountsTheMessageInTheSameStep()
    {
        ChannelRoomStore rooms = new(MemoryStore.Open("0123456789abcdef"));

        Assert.False(rooms.TryGetOrHold(ChannelSnapshots.Msg(s_customer, 1), countsAsUnread: true, out _));

        Assert.True(rooms.HasWaiting(s_customer));
        // A room whose head is before the message: the count can only come from what was noted with the hold.
        Assert.Equal(1, rooms.Add(CustomerRoom() with { LastSeq = 0 }, rooms.RemovalMark)?.UnreadCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMessagePushedWhileTheAskedConversationIsStored_IsReceivedOnce_AfterWhatWaited(bool waiting)
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.Conversations.GetConversationAsync(s_customer, Arg.Any<CancellationToken>())
                .Returns(new GetConversationOutcome(OpStatus.Ok, ChannelSnapshots.Conv(s_customer, lastSeq: 1) with { UnreadCount = 1 }));
            List<string> events = Watch(h);
            if (waiting)
            {
                h.PushChannelMessage(ChannelSnapshots.Msg(s_customer, 1));
            }

            // The room is held and nobody has been told yet: the store is writing it.
            bool pushed = false;
            store.Sink = _ =>
            {
                if (!pushed)
                {
                    pushed = true;
                    h.PushChannelMessage(ChannelSnapshots.Msg(s_customer, 2));
                }
            };
            _ = await h.Session.CustomerConversations.MakeOmnichannelConversationKnownAsync(s_customer).ConfigureAwait(true);

            Assert.True(pushed);
            Assert.Equal(
                waiting ? ["message 1", "message 2"] : ["message 2"],
                events.Where(static e => e.StartsWith("message", StringComparison.Ordinal)));
        }
    }

    private static ConversationRoomItem CustomerRoom()
        => new()
        {
            RoomId = s_customer,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            Title = "Khách",
            LastSeq = 1,
        };

    private static SessionHarness Harness(ILocalWorkspaceStore? store = null, TimeProvider? time = null)
    {
        SessionHarness h = new([OmnichannelPermissions.Read, OmnichannelPermissions.Handle], store: store, time: time);
        _ = h.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(OpStatus.Ok, []));
        _ = h.Socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationsOutcome(OpStatus.Ok, []));
        _ = h.Socket.Members.DirectoryPageAsync().Returns(NameDirectory.Page((OpStatus.Ok, [])));
        _ = h.Socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(OpStatus.Ok, []));
        _ = h.Socket.Tags.ListTagsAsync(true, Arg.Any<CancellationToken>()).Returns(new ListTagsOutcome(OpStatus.Ok, []));
        _ = h.Socket.Contacts.SyncContactsAsync(Arg.Any<CancellationToken>()).Returns(new SyncContactsOutcome(OpStatus.Ok, true, [], [], [], []));
        return h;
    }

    // What the views are told, in order: a conversation with its unread count, a message with its sequence.
    private static List<string> Watch(SessionHarness h)
    {
        List<string> events = [];
        h.Session.CustomerConversations.OmnichannelConversationChanged += room => events.Add($"room {room.UnreadCount}");
        h.Session.MessageReceived += message => events.Add($"message {message.RoomSeq}");
        return events;
    }
}
