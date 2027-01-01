// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Contacts;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Contacts;

/// <summary>Direct tests of <see cref="ChannelContactSessionService"/>.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
public sealed class ChannelContactSessionServiceTests
{
    private static readonly Guid s_a = Guid.Parse("01930000-0000-7000-8000-00000000e201");
    private static readonly Guid s_stays = Guid.Parse("01930000-0000-7000-8000-00000000f402");
    [Fact]
    public async Task UpdateCustomerInfo_Success_TrimsAndWritesTheRoom_RejectionIsItsStatus_NoAnswerThrows()
    {
        Fixture f = new(OmnichannelPermissionSet.Create(OmnichannelPermissions.Handle));
        _ = f.Rooms.Restore(ChannelRoomStoreTests.Room(s_a));
        _ = f.Socket.ChannelContacts.UpdateChannelContactAsync(ChannelSnapshots.Contact, "Lan", "0901", Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        ConversationRoomItem? changed = null;
        f.Rooms.RoomChanged += room => changed = room;

        Assert.Equal(OpStatus.Ok, await f.Service.UpdateOmnichannelCustomerInfoAsync(s_a, " Lan ", " 0901 ").ConfigureAwait(true));
        Assert.Null(changed);
        Assert.Equal("Lan", f.Rooms[s_a].Title);
        Assert.Equal("0901", f.Rooms[s_a].CustomerHandle);

        _ = f.Socket.ChannelContacts.UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<OpStatus>(_ => throw new TimeoutException("slow"));
        _ = await Assert.ThrowsAsync<TimeoutException>(() => f.Service.UpdateOmnichannelCustomerInfoAsync(s_a, "Lan", "1")).ConfigureAwait(true);

        _ = f.Socket.ChannelContacts.UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<OpStatus>(_ => throw new OperationCanceledException());
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Service.UpdateOmnichannelCustomerInfoAsync(s_a, "Lan", "1")).ConfigureAwait(true);
    }

    [Fact]
    public async Task SaveOfAMergedCustomer_MovesEveryRoomOfItToTheCustomerThatStays()
    {
        Fixture f = new(OmnichannelPermissionSet.Create(OmnichannelPermissions.Handle));
        Guid second = Guid.CreateVersion7();
        Guid unrelated = Guid.CreateVersion7();
        _ = f.Rooms.Restore(ChannelRoomStoreTests.Room(s_a));
        _ = f.Rooms.Restore(ChannelRoomStoreTests.Room(second));
        _ = f.Rooms.Restore(ChannelRoomStoreTests.Room(unrelated) with { ChannelContactId = Guid.CreateVersion7(), ContactName = "Other" });
        List<Guid> raised = [];
        f.Rooms.RoomChanged += room => raised.Add(room.RoomId);
        List<string> stored = [];
        f.Store.Sink = stored.Add;
        _ = f.Socket.ChannelContacts.UpdateChannelContactAsync(ChannelSnapshots.Contact, "Typed", "0901", Arg.Any<CancellationToken>()).Returns(OpStatus.Conflict);
        _ = f.Socket.ChannelContacts.GetChannelContactAsync(ChannelSnapshots.Contact, Arg.Any<CancellationToken>()).Returns(
            new GetChannelContactOutcome(OpStatus.Ok, new ChannelContactSnapshot(s_stays, "Stays", "0902")));

        Assert.Equal(OpStatus.Conflict, await f.Service.UpdateOmnichannelCustomerInfoAsync(s_a, "Typed", "0901").ConfigureAwait(true));

        foreach (Guid room in (Guid[])[s_a, second])
        {
            Assert.Equal((s_stays, "Stays", "Stays", "0902"), (f.Rooms[room].ChannelContactId, f.Rooms[room].Title, f.Rooms[room].ContactName, f.Rooms[room].CustomerHandle));
        }

        Assert.Equal("Other", f.Rooms[unrelated].ContactName);
        Assert.Equal(new HashSet<Guid> { s_a, second }, [.. raised]);
        Assert.Equal(["UpsertRoom", "UpsertRoom"], stored);
    }

    [Fact]
    public async Task SaveOfAMergedCustomer_WhoseReadFails_ChangesNoRoom()
    {
        Fixture f = new(OmnichannelPermissionSet.Create(OmnichannelPermissions.Handle));
        ConversationRoomItem held = f.Rooms.Restore(ChannelRoomStoreTests.Room(s_a));
        _ = f.Socket.ChannelContacts.UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Conflict);
        _ = f.Socket.ChannelContacts.GetChannelContactAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns<GetChannelContactOutcome>(_ => throw new TimeoutException());

        Assert.Equal(OpStatus.Conflict, await f.Service.UpdateOmnichannelCustomerInfoAsync(s_a, "Typed", "0901").ConfigureAwait(true));

        Assert.Equal(held, f.Rooms[s_a]);
    }

    [Fact]
    public void Push_AgainstAListSyncThatMovesTheRoomMeanwhile_LeavesTheNewContactAlone()
    {
        Fixture f = new(OmnichannelPermissionSet.Empty);
        _ = f.Rooms.Restore(ChannelRoomStoreTests.Room(s_a));
        Thread push = new(() => f.Service.OnPush(new ChannelContactSnapshot(ChannelSnapshots.Contact, "Old", "0901")));

        // The list sync holds the rooms while the push has seen the old contact and waits to write.
        _ = f.Rooms.Push(
            s_a,
            held =>
            {
                push.Start();
                Assert.True(SpinWait.SpinUntil(() => (push.ThreadState & ThreadState.WaitSleepJoin) != 0, TimeSpan.FromSeconds(30)));
                return held! with { ChannelContactId = s_stays, ContactName = "New", CustomerHandle = "0902" };
            },
            0);
        Assert.True(push.Join(TimeSpan.FromSeconds(30)));

        Assert.Equal((s_stays, "New", "0902"), (f.Rooms[s_a].ChannelContactId, f.Rooms[s_a].ContactName, f.Rooms[s_a].CustomerHandle));
    }

    [Fact]
    public async Task LoadContact_NotFoundOkAndFault()
    {
        Fixture f = new(OmnichannelPermissionSet.Empty);
        Assert.Equal(OpStatus.NotFound, (await f.Service.LoadOmnichannelContactAsync(s_a).ConfigureAwait(true)).Status);

        _ = f.Rooms.Restore(ChannelRoomStoreTests.Room(s_a));
        _ = f.Socket.ChannelContacts.GetChannelContactAsync(ChannelSnapshots.Contact, Arg.Any<CancellationToken>()).Returns(
            new GetChannelContactOutcome(OpStatus.Ok, new ChannelContactSnapshot(ChannelSnapshots.Contact, "Lan", "0901")));
        (OpStatus ok, string phone) = await f.Service.LoadOmnichannelContactAsync(s_a).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, ok);
        Assert.Equal("0901", phone);
        Assert.Equal("0901", f.Rooms[s_a].CustomerHandle);

        _ = f.Socket.ChannelContacts.GetChannelContactAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns<GetChannelContactOutcome>(_ => throw new InvalidOperationException("down"));
        Assert.Equal(OpStatus.Fault, (await f.Service.LoadOmnichannelContactAsync(s_a).ConfigureAwait(true)).Status);

        _ = f.Socket.ChannelContacts.GetChannelContactAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns<GetChannelContactOutcome>(_ => throw new OperationCanceledException());
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Service.LoadOmnichannelContactAsync(s_a)).ConfigureAwait(true);
    }

    [Fact]
    public async Task ListPhoneDuplicates_MapsTheAnswer_AndIsEmptyWithoutOne()
    {
        Fixture f = new(OmnichannelPermissionSet.Empty);
        PhoneDuplicateSnapshot found = new(s_stays, "Stays", Guid.CreateVersion7(), Guid.CreateVersion7(), ChannelKind.FacebookPage);
        _ = f.Socket.ChannelContacts.ListPhoneDuplicatesAsync(ChannelSnapshots.Contact, Arg.Any<CancellationToken>())
            .Returns(new ListPhoneDuplicatesOutcome(OpStatus.Ok, [found]));

        Assert.Equal(
            new PhoneDuplicateItem(found.ContactId, found.DisplayName, found.ConversationId, found.ChannelAccountId, found.ChannelKind),
            Assert.Single(await f.Service.ListPhoneDuplicatesAsync(ChannelSnapshots.Contact).ConfigureAwait(true)));

        // A refusal is no answer, whatever it carries.
        _ = f.Socket.ChannelContacts.ListPhoneDuplicatesAsync(ChannelSnapshots.Contact, Arg.Any<CancellationToken>())
            .Returns(new ListPhoneDuplicatesOutcome(OpStatus.Forbidden, [found]));
        Assert.Empty(await f.Service.ListPhoneDuplicatesAsync(ChannelSnapshots.Contact).ConfigureAwait(true));

        _ = f.Socket.ChannelContacts.ListPhoneDuplicatesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns<ListPhoneDuplicatesOutcome>(_ => throw new TimeoutException());
        Assert.Empty(await f.Service.ListPhoneDuplicatesAsync(ChannelSnapshots.Contact).ConfigureAwait(true));
    }

    [Fact]
    public async Task OnPush_UsesLivePermissions_UpdateReadsTheStateAtCallTime()
    {
        Fixture f = new(OmnichannelPermissionSet.Empty);
        Assert.Equal(OpStatus.Forbidden, await f.Service.UpdateOmnichannelCustomerInfoAsync(s_a, "Lan", "1").ConfigureAwait(true));

        f.State.OmnichannelPermissions = OmnichannelPermissionSet.Create(OmnichannelPermissions.Handle);

        Assert.Equal(OpStatus.NotFound, await f.Service.UpdateOmnichannelCustomerInfoAsync(s_a, "Lan", "1").ConfigureAwait(true));
    }

    private sealed class Fixture
    {
        public Fixture(OmnichannelPermissionSet permissions)
        {
            this.Socket = Substitute.For<ISocketSession>();
            this.State = new FakeWorkspaceSessionState { OmnichannelPermissions = permissions };
            this.Store = new LoggedWorkspaceStore();
            this.Rooms = new ChannelRoomStore(this.Store);
            this.Service = new ChannelContactSessionService(this.Socket.ChannelContacts, this.State, this.Rooms);
        }

        public ISocketSession Socket { get; }

        public FakeWorkspaceSessionState State { get; }

        public LoggedWorkspaceStore Store { get; }

        public ChannelRoomStore Rooms { get; }

        public ChannelContactSessionService Service { get; }
    }
}
