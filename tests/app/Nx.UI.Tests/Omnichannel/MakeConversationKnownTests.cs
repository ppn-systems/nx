// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Socket.Identity;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>Asking the server for one conversation the loaded list does not hold.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class MakeConversationKnownTests
{
    private static readonly string[] s_read = [OmnichannelPermissions.Read];
    private static readonly Guid s_listed = Guid.Parse("01930000-0000-7000-8000-00000000a001");
    private static readonly Guid s_old = Guid.Parse("01930000-0000-7000-8000-00000000a002");

    [Fact]
    public async Task HeldConversation_IsReturnedWithoutARequest()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_listed)).ConfigureAwait(true);

            (OpStatus status, ConversationRoomItem? room) = await h.Session.MakeOmnichannelConversationKnownAsync(s_listed).ConfigureAwait(true);

            Assert.Equal((OpStatus.Ok, s_listed), (status, room!.RoomId));
            _ = await h.Socket.Conversations.DidNotReceive().GetConversationAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task UnheldConversation_IsAskedOnce_Raised_Stored_AndKeepsItsCount()
    {
        InMemoryLocalWorkspaceStore store = new("0123456789abcdef");
        SessionHarness h = new(s_read, store: store) { Directory = [new OrganizationMemberSnapshot(SessionHarness.Other, "Lan", "lan@example.test")] };
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_listed)).ConfigureAwait(true);
            _ = Answering(h, ChannelSnapshots.Conv(s_old, assignees: [SessionHarness.Other]) with { UnreadCount = 2 });
            List<ConversationRoomItem> raised = [];
            h.Session.OmnichannelConversationChanged += raised.Add;

            (OpStatus status, ConversationRoomItem? room) = await h.Session.MakeOmnichannelConversationKnownAsync(s_old).ConfigureAwait(true);
            _ = await h.Session.MakeOmnichannelConversationKnownAsync(s_old).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal(("Khách", "Lan", 2), (room!.Title, room.AssigneeName, room.UnreadCount));
            Assert.Equal(s_old, Assert.Single(raised).RoomId);
            Assert.Contains(await store.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_old);
            _ = await h.Socket.Conversations.Received(1).GetConversationAsync(s_old, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TwoCallsAtOnce_ShareOneRequest_AndOneCallersCancellationLeavesTheOther()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync().ConfigureAwait(true);
            TaskCompletionSource<GetConversationOutcome> answer = Held(h);
            using CancellationTokenSource leave = new();

            Task<(OpStatus Status, ConversationRoomItem? Room)> left = h.Session.MakeOmnichannelConversationKnownAsync(s_old, leave.Token);
            Task<(OpStatus Status, ConversationRoomItem? Room)> stayed = h.Session.MakeOmnichannelConversationKnownAsync(s_old);
            await leave.CancelAsync().ConfigureAwait(true);
            // Bounded: a call that ignores its own cancellation would else wait for the answer for ever.
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => left.WaitAsync(TimeSpan.FromSeconds(10))).ConfigureAwait(true);
            answer.SetResult(new GetConversationOutcome(OpStatus.Ok, ChannelSnapshots.Conv(s_old)));

            Assert.Equal(OpStatus.Ok, (await stayed.ConfigureAwait(true)).Status);
            _ = await h.Socket.Conversations.Received(1).GetConversationAsync(s_old, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ConversationRemovedWhileAsked_IsNotFound_AndNotKept()
    {
        InMemoryLocalWorkspaceStore store = new("0123456789abcdef");
        SessionHarness h = new(s_read, store: store);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync().ConfigureAwait(true);
            TaskCompletionSource<GetConversationOutcome> answer = Held(h);
            List<ConversationRoomItem> raised = [];
            h.Session.OmnichannelConversationChanged += raised.Add;

            Task<(OpStatus Status, ConversationRoomItem? Room)> asked = h.Session.MakeOmnichannelConversationKnownAsync(s_old);
            h.PushConversationRemoved(s_old);
            answer.SetResult(new GetConversationOutcome(OpStatus.Ok, ChannelSnapshots.Conv(s_old)));

            Assert.Equal((OpStatus.NotFound, null), await asked.ConfigureAwait(true));
            Assert.Empty(raised);
            Assert.DoesNotContain(await store.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_old);
        }
    }

    [Fact]
    public async Task ConversationRemovedWhileStored_IsNotFound_NotRaised_AndNotKept()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = new(s_read, store: store);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync().ConfigureAwait(true);
            _ = Answering(h, ChannelSnapshots.Conv(s_old));
            TaskCompletionSource write = new(TaskCreationOptions.RunContinuationsAsynchronously);
            store.HoldRoomWrite = write.Task;
            List<string> events = [];
            h.Session.OmnichannelConversationChanged += _ => events.Add("changed");
            h.Session.OmnichannelConversationGone += _ => events.Add("gone");

            Task<(OpStatus Status, ConversationRoomItem? Room)> asked = h.Session.MakeOmnichannelConversationKnownAsync(s_old);
            h.PushConversationRemoved(s_old);
            write.SetResult();

            Assert.Equal((OpStatus.NotFound, null), await asked.ConfigureAwait(true));
            Assert.Equal(["gone"], events);
            Assert.DoesNotContain(await store.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_old);
        }
    }

    [Fact]
    public async Task ConversationRemovedBeforeAsking_AndGivenBack_IsStoredAgain()
    {
        InMemoryLocalWorkspaceStore store = new("0123456789abcdef");
        SessionHarness h = new(s_read, store: store);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_old)).ConfigureAwait(true);
            _ = Answering(h, ChannelSnapshots.Conv(s_old));
            h.PushConversationRemoved(s_old);

            (OpStatus status, _) = await h.Session.MakeOmnichannelConversationKnownAsync(s_old).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Contains(await store.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_old);
        }
    }

    [Fact]
    public async Task ConversationPushedWhileAsked_IsReturnedAsPushed()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync().ConfigureAwait(true);
            TaskCompletionSource<GetConversationOutcome> answer = Held(h);

            Task<(OpStatus Status, ConversationRoomItem? Room)> asked = h.Session.MakeOmnichannelConversationKnownAsync(s_old);
            h.PushConversation(ChannelSnapshots.Conv(s_old, lastSeq: 9));
            answer.SetResult(new GetConversationOutcome(OpStatus.Ok, ChannelSnapshots.Conv(s_old, lastSeq: 3)));

            Assert.Equal(9, (await asked.ConfigureAwait(true)).Room!.LastSeq);
        }
    }

    [Fact]
    public async Task SignOutWhileAsked_AddsNothing()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = new(s_read, store: store);
        await h.SeedChannelRoomsAsync().ConfigureAwait(true);
        TaskCompletionSource<GetConversationOutcome> answer = Held(h);
        List<ConversationRoomItem> raised = [];
        h.Session.OmnichannelConversationChanged += raised.Add;

        Task<(OpStatus Status, ConversationRoomItem? Room)> asked = h.Session.MakeOmnichannelConversationKnownAsync(s_old);
        await h.DisposeAsync().ConfigureAwait(true);
        int written = h.Log.Count(static e => e == "UpsertRoom");
        answer.SetResult(new GetConversationOutcome(OpStatus.Ok, ChannelSnapshots.Conv(s_old)));

        Assert.Equal((OpStatus.Unavailable, null), await asked.ConfigureAwait(true));
        Assert.Empty(raised);
        Assert.Equal(written, h.Log.Count(static e => e == "UpsertRoom"));
    }

    [Fact]
    public async Task NoConnection_IsUnavailable_AndTheNextCallAsksAgain()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync().ConfigureAwait(true);
            _ = h.Socket.Conversations.GetConversationAsync(s_old, Arg.Any<CancellationToken>())
                .Returns(
                    _ => Task.FromException<GetConversationOutcome>(new IOException("offline")),
                    _ => Task.FromResult(new GetConversationOutcome(OpStatus.NotFound, null)));

            (OpStatus offline, ConversationRoomItem? none) = await h.Session.MakeOmnichannelConversationKnownAsync(s_old).ConfigureAwait(true);
            (OpStatus gone, _) = await h.Session.MakeOmnichannelConversationKnownAsync(s_old).ConfigureAwait(true);

            Assert.Equal((OpStatus.Unavailable, null, OpStatus.NotFound), (offline, none, gone));
        }
    }

    [Fact]
    public async Task CustomerAccessTaken_AsksNothing()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync().ConfigureAwait(true);
            _ = Answering(h, ChannelSnapshots.Conv(s_old));
            h.PushMemberPermissions();

            (OpStatus status, ConversationRoomItem? room) = await h.Session.MakeOmnichannelConversationKnownAsync(s_old).ConfigureAwait(true);

            Assert.Equal((OpStatus.NotFound, null), (status, room));
            _ = await h.Socket.Conversations.DidNotReceive().GetConversationAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AddedConversation_SurvivesAFullListLoad_WhileItIsOpen()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            // A full page, so that the list says nothing about what it does not hold.
            ConversationSnapshot[] page = [.. Enumerable.Range(0, 200).Select(static _ => ChannelSnapshots.Conv(Guid.CreateVersion7()))];
            await h.SeedChannelRoomsAsync(page).ConfigureAwait(true);
            _ = Answering(h, ChannelSnapshots.Conv(s_old));
            _ = await h.Session.MakeOmnichannelConversationKnownAsync(s_old).ConfigureAwait(true);
            _ = await h.Session.ReloadMembersAsync(s_old).ConfigureAwait(true);

            IReadOnlyList<ConversationRoomItem> reloaded = await h.Session.LoadRoomsAsync().ConfigureAwait(true);

            Assert.Contains(reloaded, static r => r.RoomId == s_old);
        }
    }

    [Fact]
    public async Task ConversationOfAnAccountThatIsSignedOut_IsAddedAsUnableToSend()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync().ConfigureAwait(true);
            h.PushChannelAccount(ChannelSnapshots.AccountSnap(ChannelAccountState.NeedsRelogin));
            _ = Answering(h, ChannelSnapshots.Conv(s_old));

            (_, ConversationRoomItem? room) = await h.Session.MakeOmnichannelConversationKnownAsync(s_old).ConfigureAwait(true);

            Assert.True(room!.IsExternalSendUnavailable);
        }
    }

    [Fact]
    public async Task Showcase_GivesACustomerConversationItHolds_AndNoOther()
    {
        ShowcaseWorkspaceSession session = new(TimeProvider.System);
        await using (session.ConfigureAwait(true))
        {
            IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync().ConfigureAwait(true);
            ConversationRoomItem customer = rooms.First(static r => r.Section == WorkspaceSection.Omnichannel);
            ConversationRoomItem internalRoom = rooms.First(static r => r.Section == WorkspaceSection.InternalChat);

            (OpStatus status, ConversationRoomItem? room) = await session.MakeOmnichannelConversationKnownAsync(customer.RoomId).ConfigureAwait(true);

            Assert.Equal((OpStatus.Ok, customer.RoomId), (status, room!.RoomId));
            Assert.Equal((OpStatus.NotFound, null), await session.MakeOmnichannelConversationKnownAsync(internalRoom.RoomId).ConfigureAwait(true));
            Assert.Equal((OpStatus.NotFound, null), await session.MakeOmnichannelConversationKnownAsync(Guid.CreateVersion7()).ConfigureAwait(true));
        }
    }

    private static object Answering(SessionHarness h, ConversationSnapshot conversation)
        => h.Socket.Conversations.GetConversationAsync(conversation.ConversationId, Arg.Any<CancellationToken>())
            .Returns(new GetConversationOutcome(OpStatus.Ok, conversation));

    private static TaskCompletionSource<GetConversationOutcome> Held(SessionHarness h)
    {
        TaskCompletionSource<GetConversationOutcome> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = h.Socket.Conversations.GetConversationAsync(s_old, Arg.Any<CancellationToken>()).Returns(answer.Task);
        return answer;
    }
}
