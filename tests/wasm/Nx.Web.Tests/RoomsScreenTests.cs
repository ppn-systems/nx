// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>The <c>/rooms</c> page: one request per page, confirmed changes, and refusals in words.</summary>
public sealed class RoomsScreenTests
{
    private static readonly Guid s_admin = Guid.CreateVersion7();
    private static readonly Guid s_teacher = Guid.CreateVersion7();
    private static readonly Guid s_pupil = Guid.CreateVersion7();

    private readonly IRoomAdministrationSocketClient _client = Substitute.For<IRoomAdministrationSocketClient>();
    private readonly IMemberSocketClient _directory = Substitute.For<IMemberSocketClient>();
    private readonly AdministeredRoomSnapshot _room = Room("Lớp 10A");

    private RoomsScreen Screen() => new(() => _client, () => _directory, static () => s_admin);

    [Fact]
    public async Task Load_AsksOnce_AndTheNextPageStartsAfterTheLastRoom()
    {
        this.Lists(hasMore: true, _room);
        RoomsScreen screen = this.Screen();
        screen.Query = "  lớp  ";

        await screen.LoadAsync().ConfigureAwait(true);

        _ = _client.Received(1).ListRoomsAsync("lớp", AdministeredRoomKindFilter.Any, AdministeredRoomFilter.None, Guid.Empty, 50, Arg.Any<CancellationToken>());
        Assert.Equal(_room, Assert.Single(screen.Rooms));
        Assert.True(screen.HasMore);

        await screen.LoadMoreAsync().ConfigureAwait(true);

        _ = _client.Received(1).ListRoomsAsync("lớp", AdministeredRoomKindFilter.Any, AdministeredRoomFilter.None, _room.RoomId, 50, Arg.Any<CancellationToken>());
        Assert.Equal(2, screen.Rooms.Count);
    }

    [Fact]
    public async Task Filters_CombineAndReload()
    {
        this.Lists(hasMore: false);
        RoomsScreen screen = this.Screen();

        await screen.SetKindAsync(AdministeredRoomKindFilter.Private).ConfigureAwait(true);
        await screen.SetFilterAsync(AdministeredRoomFilter.WithoutOwner, on: true).ConfigureAwait(true);
        await screen.SetFilterAsync(AdministeredRoomFilter.Closed, on: true).ConfigureAwait(true);
        await screen.SetFilterAsync(AdministeredRoomFilter.WithoutOwner, on: false).ConfigureAwait(true);

        Assert.Equal(AdministeredRoomFilter.Closed, screen.Filter);
        _ = _client.Received(1).ListRoomsAsync(string.Empty, AdministeredRoomKindFilter.Private, AdministeredRoomFilter.Closed, Guid.Empty, 50, Arg.Any<CancellationToken>());
        Assert.True(screen.IsLoaded);
    }

    [Fact]
    public async Task FailedList_SaysSo_AndARetryLoads()
    {
        _ = _client.ListRoomsAsync(default!, default, default, default, default, default)
            .ReturnsForAnyArgs(
                Task.FromResult(new AdministeredRoomsOutcome(OpStatus.Unavailable, [], false)),
                Task.FromResult(new AdministeredRoomsOutcome(OpStatus.Ok, [_room], false)));
        RoomsScreen screen = this.Screen();

        await screen.LoadAsync().ConfigureAwait(true);
        Assert.NotNull(screen.ListErrorKey);
        Assert.False(screen.IsLoaded);

        await screen.LoadAsync().ConfigureAwait(true);
        Assert.Null(screen.ListErrorKey);
        _ = Assert.Single(screen.Rooms);
    }

    [Fact]
    public async Task Members_ShowOwnersFirst_AndTheNextPageFollowsTheServerOrder()
    {
        this.Members(hasMore: true, Member(s_pupil, "An"), Member(s_teacher, "Bình", RoomMemberRole.Owner));
        RoomsScreen screen = this.Screen();

        await screen.OpenAsync(_room).ConfigureAwait(true);

        Assert.Equal([s_teacher, s_pupil], screen.Members.Select(static m => m.MemberId));

        await screen.LoadMoreMembersAsync().ConfigureAwait(true);

        _ = _client.Received(1).ListMembersAsync(_room.RoomId, s_teacher, 50, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task NobodyCanBeAdded_ToAnAutomaticOrAClosedRoom(bool managed, bool closed)
    {
        this.Members(hasMore: false);
        RoomsScreen screen = this.Screen();
        await screen.OpenAsync(_room with { IsManaged = managed, IsClosed = closed }).ConfigureAwait(true);

        screen.Pick(s_teacher);

        Assert.False(screen.CanAdd);
        Assert.Null(screen.Pending);
    }

    [Fact]
    public async Task PickingYourselfOrAMember_IsExplained_AndNothingIsAsked()
    {
        this.Members(hasMore: false, Member(s_pupil, "An"));
        RoomsScreen screen = this.Screen();
        await screen.OpenAsync(_room).ConfigureAwait(true);

        screen.Pick(s_admin);
        Assert.Equal("Rooms_SelfAdd", screen.PickNoticeKey);
        Assert.Null(screen.Pending);

        screen.Pick(s_pupil);
        Assert.Equal("Rooms_AlreadyMember", screen.PickNoticeKey);
        Assert.Null(screen.Pending);

        screen.Pick(s_teacher);
        Assert.Null(screen.PickNoticeKey);
        Assert.Equal(RoomActionKind.AddMember, screen.Pending!.Kind);
        _ = _client.DidNotReceiveWithAnyArgs().AddMembersAsync(default, default!, default);
    }

    [Fact]
    public async Task ConfirmedChange_IsSent_AndTheRoomIsReadAgain()
    {
        this.Members(hasMore: false, Member(s_pupil, "An"));
        this.Lists(hasMore: false, _room with { OwnerCount = 1 });
        _ = _client.SetRoleAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        RoomsScreen screen = this.Screen();
        await screen.LoadAsync().ConfigureAwait(true);
        await screen.OpenAsync(_room).ConfigureAwait(true);
        screen.Ask(new RoomAction(RoomActionKind.AppointOwner, s_pupil, "An"));
        _client.ClearReceivedCalls();

        Assert.True(await screen.ConfirmAsync().ConfigureAwait(true));

        _ = _client.Received(1).SetRoleAsync(_room.RoomId, s_pupil, RoomMemberRole.Owner, Arg.Any<CancellationToken>());
        _ = _client.ReceivedWithAnyArgs(1).ListMembersAsync(default, default, default, default);
        Assert.Null(screen.Pending);
        Assert.Equal(1, screen.Selected!.OwnerCount);
        Assert.Equal(1, Assert.Single(screen.Rooms).OwnerCount);
    }

    [Fact]
    public async Task Closing_ShowsTheRoomClosed_WithoutReadingTheMembersAgain()
    {
        this.Members(hasMore: false);
        this.Lists(hasMore: false, _room with { IsClosed = true });
        _ = _client.SetClosedAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        RoomsScreen screen = this.Screen();
        await screen.OpenAsync(_room).ConfigureAwait(true);
        screen.Ask(new RoomAction(RoomActionKind.Close, Guid.Empty, _room.Name));
        _client.ClearReceivedCalls();

        Assert.True(await screen.ConfirmAsync().ConfigureAwait(true));

        _ = _client.Received(1).SetClosedAsync(_room.RoomId, true, Arg.Any<CancellationToken>());
        _ = _client.DidNotReceiveWithAnyArgs().ListMembersAsync(default, default, default, default);
        Assert.True(screen.Selected!.IsClosed);
    }

    [Theory]
    [InlineData(OpStatus.Forbidden, "Rooms_Error_Forbidden")]
    [InlineData(OpStatus.NotFound, "Rooms_Error_Gone")]
    public async Task RefusedChange_StaysOnTheQuestion_InWords(OpStatus status, string key)
    {
        this.Members(hasMore: false);
        this.Lists(hasMore: false, _room);
        _ = _client.SetClosedAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(status));
        RoomsScreen screen = this.Screen();
        await screen.OpenAsync(_room).ConfigureAwait(true);
        screen.Ask(new RoomAction(RoomActionKind.Close, Guid.Empty, _room.Name));

        Assert.False(await screen.ConfirmAsync().ConfigureAwait(true));

        Assert.Equal(key, screen.ActionErrorKey);
        Assert.NotNull(screen.Pending);
    }

    [Fact]
    public async Task ThePeopleToSearch_AreLoadedOnce_AndAFailureCanBeRetried()
    {
        IReadOnlyList<OrganizationMemberSnapshot> people = [new(s_teacher, "Bình", "b@nx.vn")];
        _ = _directory.ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).Returns(
            Task.FromResult((OpStatus.Unavailable, (IReadOnlyList<OrganizationMemberSnapshot>)[])),
            Task.FromResult((OpStatus.Ok, people)));
        RoomsScreen screen = this.Screen();

        await screen.LoadPeopleAsync().ConfigureAwait(true);
        Assert.Equal("Rooms_PeopleFailed", screen.PeopleErrorKey);
        await screen.LoadPeopleAsync().ConfigureAwait(true);
        await screen.LoadPeopleAsync().ConfigureAwait(true);

        Assert.Null(screen.PeopleErrorKey);
        _ = _directory.Received(2).ListOrganizationMembersAsync(Arg.Any<CancellationToken>());
    }

    private static AdministeredRoomSnapshot Room(string name)
        => new(Guid.CreateVersion7(), RoomKind.PrivateChannel, name, 2, 0, [], 1_700_000_000_000, 1_690_000_000_000, false, false, false, false);

    private static RoomMemberSnapshot Member(Guid id, string name, RoomMemberRole role = RoomMemberRole.Member)
        => new(id, name, role, Guid.Empty);

    private void Lists(bool hasMore, params AdministeredRoomSnapshot[] rooms)
        => _ = _client.ListRoomsAsync(default!, default, default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult(new AdministeredRoomsOutcome(OpStatus.Ok, rooms, hasMore)));

    private void Members(bool hasMore, params RoomMemberSnapshot[] members)
        => _ = _client.ListMembersAsync(default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult(new AdministeredRoomMembersOutcome(OpStatus.Ok, _room.RoomId, members, hasMore)));
}
