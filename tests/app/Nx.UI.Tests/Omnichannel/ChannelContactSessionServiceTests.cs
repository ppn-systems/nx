// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>Direct tests of <see cref="ChannelContactSessionService"/>.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
public sealed class ChannelContactSessionServiceTests
{
    private static readonly Guid s_a = Guid.Parse("01930000-0000-7000-8000-00000000e201");
    private static readonly Guid s_b = Guid.Parse("01930000-0000-7000-8000-00000000e202");

    [Fact]
    public async Task UpdateCustomerInfo_GatesAreCheckedInOrder_ForbiddenThenInvalidThenNotFound()
    {
        Fixture f = new(OmnichannelPermissionSet.Empty);
        Assert.Equal(OpStatus.Forbidden, await f.Service.UpdateOmnichannelCustomerInfoAsync(s_a, " ", "1").ConfigureAwait(true));

        f.State.OmnichannelPermissions = OmnichannelPermissionSet.Create(OmnichannelPermissions.Handle);
        Assert.Equal(OpStatus.Invalid, await f.Service.UpdateOmnichannelCustomerInfoAsync(s_a, " ", "1").ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await f.Service.UpdateOmnichannelCustomerInfoAsync(s_a, "Lan", "1").ConfigureAwait(true));
        _ = await f.Socket.ChannelContacts.DidNotReceive().UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task UpdateCustomerInfo_Success_TrimsAndWritesTheRoom_SocketThrowIsFault_CancellationPropagates()
    {
        Fixture f = new(OmnichannelPermissionSet.Create(OmnichannelPermissions.Handle));
        f.Rooms[s_a] = ChannelRoomStoreTests.Room(s_a);
        _ = f.Socket.ChannelContacts.UpdateChannelContactAsync(ChannelSnapshots.Contact, "Lan", "0901", Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

        Assert.Equal(OpStatus.Ok, await f.Service.UpdateOmnichannelCustomerInfoAsync(s_a, " Lan ", " 0901 ").ConfigureAwait(true));
        Assert.Equal("Lan", f.Rooms[s_a].Title);
        Assert.Equal("0901", f.Rooms[s_a].CustomerHandle);

        _ = f.Socket.ChannelContacts.UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<OpStatus>(_ => throw new InvalidOperationException("down"));
        Assert.Equal(OpStatus.Fault, await f.Service.UpdateOmnichannelCustomerInfoAsync(s_a, "Lan", "1").ConfigureAwait(true));

        _ = f.Socket.ChannelContacts.UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<OpStatus>(_ => throw new OperationCanceledException());
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Service.UpdateOmnichannelCustomerInfoAsync(s_a, "Lan", "1")).ConfigureAwait(true);
    }

    [Fact]
    public async Task LoadContact_NotFoundOkAndFault()
    {
        Fixture f = new(OmnichannelPermissionSet.Empty);
        Assert.Equal(OpStatus.NotFound, (await f.Service.LoadOmnichannelContactAsync(s_a).ConfigureAwait(true)).Status);

        f.Rooms[s_a] = ChannelRoomStoreTests.Room(s_a);
        _ = f.Socket.ChannelContacts.GetChannelContactAsync(ChannelSnapshots.Contact, Arg.Any<CancellationToken>()).Returns(
            new GetChannelContactOutcome(OpStatus.Ok, new ChannelContactSnapshot(ChannelSnapshots.Contact, "Lan", "0901", Guid.Empty, [], 0)));
        (OpStatus ok, string phone) = await f.Service.LoadOmnichannelContactAsync(s_a).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, ok);
        Assert.Equal("0901", phone);
        Assert.Equal("0901", f.Rooms[s_a].CustomerHandle);

        _ = f.Socket.ChannelContacts.GetChannelContactAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns<GetChannelContactOutcome>(_ => throw new InvalidOperationException("down"));
        Assert.Equal(OpStatus.Fault, (await f.Service.LoadOmnichannelContactAsync(s_a).ConfigureAwait(true)).Status);
    }

    [Fact]
    public void OnPush_UpdatesEveryMatchingRoom_BlankNameKeepsTitle_AndRaisesOncePerRoom()
    {
        Fixture f = new(OmnichannelPermissionSet.Empty);
        f.Rooms[s_a] = ChannelRoomStoreTests.Room(s_a);
        f.Rooms[s_b] = ChannelRoomStoreTests.Room(s_b) with { ChannelContactId = Guid.NewGuid() };
        List<ConversationRoomItem> raised = [];
        f.Rooms.RoomChanged += raised.Add;

        f.Service.OnPush(new ChannelContactSnapshot(ChannelSnapshots.Contact, "  ", "0902", Guid.Empty, [], 0));

        ConversationRoomItem room = Assert.Single(raised);
        Assert.Equal("Khách", room.Title);
        Assert.Equal("0902", room.CustomerHandle);
        Assert.Equal(string.Empty, f.Rooms[s_b].CustomerHandle);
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
            this.Rooms = new ChannelRoomStore(new LoggedWorkspaceStore());
            this.Service = new ChannelContactSessionService(this.Socket.ChannelContacts, this.State, this.Rooms);
        }

        public ISocketSession Socket { get; }

        public FakeWorkspaceSessionState State { get; }

        public ChannelRoomStore Rooms { get; }

        public ChannelContactSessionService Service { get; }
    }
}
