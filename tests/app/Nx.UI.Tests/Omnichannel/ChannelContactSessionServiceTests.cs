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
    [Fact]
    public async Task UpdateCustomerInfo_Success_TrimsAndWritesTheRoom_RejectionIsItsStatus_NoAnswerThrows()
    {
        Fixture f = new(OmnichannelPermissionSet.Create(OmnichannelPermissions.Handle));
        _ = f.Rooms.Restore(ChannelRoomStoreTests.Room(s_a));
        _ = f.Socket.ChannelContacts.UpdateChannelContactAsync(ChannelSnapshots.Contact, "Lan", "0901", Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

        Assert.Equal(OpStatus.Ok, await f.Service.UpdateOmnichannelCustomerInfoAsync(s_a, " Lan ", " 0901 ").ConfigureAwait(true));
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
    public async Task LoadContact_NotFoundOkAndFault()
    {
        Fixture f = new(OmnichannelPermissionSet.Empty);
        Assert.Equal(OpStatus.NotFound, (await f.Service.LoadOmnichannelContactAsync(s_a).ConfigureAwait(true)).Status);

        _ = f.Rooms.Restore(ChannelRoomStoreTests.Room(s_a));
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
