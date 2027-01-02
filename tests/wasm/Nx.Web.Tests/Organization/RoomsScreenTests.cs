// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Administration;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Identity;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Web.ViewModels.Screens.Organization;
using Nx.Web.ViewModels.Screens.People;
using Xunit;

namespace Nx.Web.Tests.Organization;

/// <summary>The <c>/rooms</c> page: numbered pages, what the address says, confirmed changes, and refusals in words.</summary>
public sealed class RoomsScreenTests
{
    private static readonly Guid s_admin = Guid.CreateVersion7();
    private static readonly Guid s_teacher = Guid.CreateVersion7();
    private static readonly Guid s_pupil = Guid.CreateVersion7();

    private readonly IRoomAdministrationSocketClient _client = Substitute.For<IRoomAdministrationSocketClient>();
    private readonly IMemberSocketClient _directory = Substitute.For<IMemberSocketClient>();
    private readonly AdministeredRoomSnapshot _room = Room("Lớp 10A");

    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(30);

    private RoomsScreen Screen(TimeProvider? time = null) => new(() => _client, () => _directory, static () => s_admin, time);

    private async Task SearchAsync(RoomsScreen screen, FakeTimeProvider time, string text)
    {
        Task search = screen.SetMemberQueryAsync(text);
        time.Advance(MemberSearch.Debounce);
        await search.WaitAsync(s_patience).ConfigureAwait(false);
    }

    private static Task<AdministeredRoomMembersOutcome> Page(int total, params RoomMemberSnapshot[] members)
        => Task.FromResult(new AdministeredRoomMembersOutcome(OpStatus.Ok, members, false) { Total = new PagedTotal(total, false) });

    private static Task<AdministeredRoomsOutcome> RoomsPage(int total, params AdministeredRoomSnapshot[] rooms)
        => Task.FromResult(new AdministeredRoomsOutcome(OpStatus.Ok, rooms, false) { Total = new PagedTotal(total, false) });

    [Fact]
    public async Task Rooms_ComeByPageAndOrder_AndThePageShownReplacesTheOneBefore()
    {
        this.Lists(total: 120, _room);
        using RoomsScreen screen = this.Screen();
        screen.Query = "  lớp  ";

        await screen.SearchAsync().ConfigureAwait(true);

        _ = _client.Received(1).ListRoomsPageAsync("lớp", AdministeredRoomKindFilter.Any, AdministeredRoomFilter.None, 1, AdministeredRoomSort.Name, false, 50, Arg.Any<CancellationToken>());
        Assert.Equal(120, screen.Total.Total);

        await screen.TurnAsync(2).ConfigureAwait(true);
        _ = _client.Received(1).ListRoomsPageAsync("lớp", AdministeredRoomKindFilter.Any, AdministeredRoomFilter.None, 2, AdministeredRoomSort.Name, false, 50, Arg.Any<CancellationToken>());
        _ = Assert.Single(screen.Rooms);

        // Another order is another question: page 1 again, the most members first, and the same head turns it around.
        await screen.SortAsync(AdministeredRoomSort.Members).ConfigureAwait(true);
        _ = _client.Received(1).ListRoomsPageAsync("lớp", AdministeredRoomKindFilter.Any, AdministeredRoomFilter.None, 1, AdministeredRoomSort.Members, true, 50, Arg.Any<CancellationToken>());
        await screen.SortAsync(AdministeredRoomSort.Members).ConfigureAwait(true);
        _ = _client.Received(1).ListRoomsPageAsync("lớp", AdministeredRoomKindFilter.Any, AdministeredRoomFilter.None, 1, AdministeredRoomSort.Members, false, 50, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheAddress_SaysFiltersOrderAndPage_ButNeverTheSearchText()
    {
        this.Lists(total: 120, _room);
        using RoomsScreen screen = this.Screen();
        Assert.True(screen.Read("rooms?kind=private&owner=none&closed=1&sort=activity&dir=desc&page=2"));
        await screen.LoadAsync().ConfigureAwait(true);

        _ = _client.Received(1).ListRoomsPageAsync(
            string.Empty, AdministeredRoomKindFilter.Private, AdministeredRoomFilter.WithoutOwner | AdministeredRoomFilter.Closed, 2,
            AdministeredRoomSort.LastActivity, true, 50, Arg.Any<CancellationToken>());
        Assert.Equal("rooms?kind=private&owner=none&closed=1&sort=activity&dir=desc&page=2", screen.Address());
        Assert.False(screen.Read(screen.Address()));

        screen.Query = "Bí mật";
        await screen.SearchAsync().ConfigureAwait(true);
        await screen.TurnAsync(2).ConfigureAwait(true);

        // With search text in the question no page is said: page 2 of another question would be a wrong link.
        Assert.Equal("rooms?kind=private&owner=none&closed=1&sort=activity&dir=desc", screen.Address());
        Assert.Equal("rooms?kind=private&owner=none&closed=1&sort=activity&dir=desc", screen.Address(page: 3));
    }

    [Fact]
    public async Task APagePastTheEnd_BecomesTheLastOne()
    {
        _ = _client.ListRoomsPageAsync(default!, default, default, default, default, default, default, default)
            .ReturnsForAnyArgs(RoomsPage(60), RoomsPage(60, _room));
        using RoomsScreen screen = this.Screen();
        _ = screen.Read("rooms?page=9");

        await screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(2, screen.Pages.Page);
        _ = Assert.Single(screen.Rooms);
        Assert.Equal("rooms?page=2", screen.Address());
    }

    [Fact]
    public async Task Filters_CombineAndGoBackToTheFirstPage()
    {
        this.Lists(total: 0);
        using RoomsScreen screen = this.Screen();
        _ = screen.Read("rooms?page=3");

        await screen.SetKindAsync(AdministeredRoomKindFilter.Private).ConfigureAwait(true);
        await screen.SetFilterAsync(AdministeredRoomFilter.WithoutOwner, on: true).ConfigureAwait(true);
        await screen.SetFilterAsync(AdministeredRoomFilter.Closed, on: true).ConfigureAwait(true);
        await screen.SetFilterAsync(AdministeredRoomFilter.WithoutOwner, on: false).ConfigureAwait(true);

        Assert.Equal(AdministeredRoomFilter.Closed, screen.Filter);
        _ = _client.Received(1).ListRoomsPageAsync(string.Empty, AdministeredRoomKindFilter.Private, AdministeredRoomFilter.Closed, 1, AdministeredRoomSort.Name, false, 50, Arg.Any<CancellationToken>());
        Assert.True(screen.IsLoaded);

        await screen.ClearAsync(search: true).ConfigureAwait(true);
        Assert.Equal("rooms", screen.Address());
    }

    [Fact]
    public async Task FailedList_SaysSo_ShowsNoRows_AndARetryLoads()
    {
        _ = _client.ListRoomsPageAsync(default!, default, default, default, default, default, default, default)
            .ReturnsForAnyArgs(
                RoomsPage(1, _room),
                Task.FromResult(new AdministeredRoomsOutcome(OpStatus.Unavailable, [], false)),
                RoomsPage(1, _room));
        using RoomsScreen screen = this.Screen();
        await screen.LoadAsync().ConfigureAwait(true);

        await screen.LoadAsync().ConfigureAwait(true);
        Assert.NotNull(screen.ListErrorKey);
        Assert.False(screen.IsLoaded);
        Assert.Empty(screen.Rooms);

        await screen.LoadAsync().ConfigureAwait(true);
        Assert.Null(screen.ListErrorKey);
        _ = Assert.Single(screen.Rooms);
    }

    [Fact]
    public async Task Members_AreNumberedPages_ShownAsTheyCome_AndASearchStartsAtTheFirst()
    {
        // Not sorted by role or name: whatever order the server sends is the order shown.
        this.Members(total: 60, Member(s_pupil, "Bình"), Member(s_teacher, "An", RoomMemberRole.Owner));
        FakeTimeProvider time = new();
        using RoomsScreen screen = this.Screen(time);

        await screen.OpenAsync(_room).ConfigureAwait(true);
        Assert.Equal([s_pupil, s_teacher], screen.Members.Select(static m => m.MemberId));
        Assert.Equal(60, screen.MembersTotal.Total);

        await screen.TurnMembersAsync(2).ConfigureAwait(true);
        _ = _client.Received(1).ListMembersPageAsync(_room.RoomId, string.Empty, 2, 50, Arg.Any<CancellationToken>());

        await this.SearchAsync(screen, time, "an").ConfigureAwait(true);
        _ = _client.Received(1).ListMembersPageAsync(_room.RoomId, "an", 1, 50, Arg.Any<CancellationToken>());
        Assert.Equal(1, screen.MemberPages.Page);
    }

    [Fact]
    public async Task MemberSearch_WaitsForAPauseInTyping_AndSendsTheLastTextOnce()
    {
        this.Members(total: 0);
        FakeTimeProvider time = new();
        using RoomsScreen screen = this.Screen(time);
        await screen.OpenAsync(_room).ConfigureAwait(true);
        _client.ClearReceivedCalls();

        Task first = screen.SetMemberQueryAsync("m");
        time.Advance(MemberSearch.Debounce - TimeSpan.FromMilliseconds(1));
        Task second = screen.SetMemberQueryAsync("mai ");
        time.Advance(MemberSearch.Debounce - TimeSpan.FromMilliseconds(1));

        _ = _client.DidNotReceiveWithAnyArgs().ListMembersPageAsync(default, default!, default, default, default);
        Assert.True(screen.IsLoadingMembers);

        time.Advance(TimeSpan.FromMilliseconds(1));
        await Task.WhenAll(first, second).WaitAsync(s_patience).ConfigureAwait(true);

        _ = _client.ReceivedWithAnyArgs(1).ListMembersPageAsync(default, default!, default, default, default);
        _ = _client.Received(1).ListMembersPageAsync(_room.RoomId, "mai", 1, 50, Arg.Any<CancellationToken>());
        Assert.Equal("mai ", screen.MemberQuery);
        Assert.False(screen.IsLoadingMembers);

        // Only the spaces around it changed: the same search.
        await screen.SetMemberQueryAsync("mai").ConfigureAwait(true);
        _ = _client.ReceivedWithAnyArgs(1).ListMembersPageAsync(default, default!, default, default, default);
    }

    [Fact]
    public async Task AnAnswerToAnEarlierText_NeverReplacesANewerOne()
    {
        this.Members(total: 0);
        FakeTimeProvider time = new();
        using RoomsScreen screen = this.Screen(time);
        await screen.OpenAsync(_room).ConfigureAwait(true);
        TaskCompletionSource<AdministeredRoomMembersOutcome> old = new();
        TaskCompletionSource sent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _client.ListMembersPageAsync(_room.RoomId, "an", 1, 50, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            sent.SetResult();
            return old.Task;
        });
        _ = _client.ListMembersPageAsync(_room.RoomId, "anh", 1, 50, Arg.Any<CancellationToken>())
            .Returns(Page(1, Member(s_teacher, "Anh")));

        Task first = screen.SetMemberQueryAsync("an");
        time.Advance(MemberSearch.Debounce);
        await sent.Task.WaitAsync(s_patience).ConfigureAwait(true);
        Task second = screen.SetMemberQueryAsync("anh");
        // The older answer arrives while the newer text is still waiting for its pause.
        old.SetResult(new AdministeredRoomMembersOutcome(OpStatus.Ok, [Member(s_pupil, "An")], true) { Total = new PagedTotal(1, false) });
        await first.WaitAsync(s_patience).ConfigureAwait(true);

        Assert.Empty(screen.Members);

        time.Advance(MemberSearch.Debounce);
        await second.WaitAsync(s_patience).ConfigureAwait(true);

        Assert.Equal([s_teacher], screen.Members.Select(static m => m.MemberId));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LeavingTheRoomOrThePage_DropsTheSearchStillWaiting(bool anotherRoom)
    {
        this.Members(total: 0);
        FakeTimeProvider time = new();
        RoomsScreen screen = this.Screen(time);
        await screen.OpenAsync(_room).ConfigureAwait(true);
        Task waiting = screen.SetMemberQueryAsync("mai");
        _client.ClearReceivedCalls();

        if (anotherRoom)
        {
            await screen.OpenAsync(Room("Lớp 10B")).ConfigureAwait(true);
            Assert.Equal(string.Empty, screen.MemberQuery);
        }
        else
        {
            screen.Dispose();
        }

        time.Advance(MemberSearch.Debounce);
        await waiting.WaitAsync(s_patience).ConfigureAwait(true);

        _ = _client.DidNotReceive().ListMembersPageAsync(Arg.Any<Guid>(), "mai", Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        screen.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoMembers_NobodyMatches_AndAFailure_AreToldApart(bool throws)
    {
        this.Members(total: 1, Member(s_pupil, "An"));
        FakeTimeProvider time = new();
        using RoomsScreen screen = this.Screen(time);
        await screen.OpenAsync(_room).ConfigureAwait(true);
        Assert.False(screen.IsMemberSearchAnswer);
        if (throws)
        {
            _ = _client.ListMembersPageAsync(default, default!, default, default, default)
                .ReturnsForAnyArgs(Task.FromException<AdministeredRoomMembersOutcome>(new TimeoutException()));
        }
        else
        {
            _ = _client.ListMembersPageAsync(default, default!, default, default, default)
                .ReturnsForAnyArgs(Task.FromResult(new AdministeredRoomMembersOutcome(OpStatus.Unavailable, [], false)));
        }

        await this.SearchAsync(screen, time, "zz").ConfigureAwait(true);

        // The rows of the text before are not shown as the answer to this one.
        Assert.NotNull(screen.MembersErrorKey);
        Assert.Empty(screen.Members);
        Assert.Equal(0, screen.MembersTotal.Total);

        _ = _client.ListMembersPageAsync(default, default!, default, default, default).ReturnsForAnyArgs(Page(0));
        await screen.LoadMembersAsync().ConfigureAwait(true);

        Assert.Null(screen.MembersErrorKey);
        Assert.True(screen.IsMemberSearchAnswer);

        await this.SearchAsync(screen, time, string.Empty).ConfigureAwait(true);
        Assert.False(screen.IsMemberSearchAnswer);
    }

    [Theory]
    [InlineData(RoomActionKind.RemoveMember)]
    [InlineData(RoomActionKind.RemoveOwner)]
    public async Task AfterAChange_TheListStaysAtTheSearch_AndShowsTheNewState(RoomActionKind kind)
    {
        this.Members(total: 1, Member(s_pupil, "An"));
        this.Lists(total: 1, _room);
        _ = _client.SetRoleAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        _ = _client.RemoveMemberAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        FakeTimeProvider time = new();
        using RoomsScreen screen = this.Screen(time);
        await screen.OpenAsync(_room).ConfigureAwait(true);
        await this.SearchAsync(screen, time, "an").ConfigureAwait(true);
        _ = _client.ListMembersPageAsync(_room.RoomId, "an", 1, 50, Arg.Any<CancellationToken>())
            .Returns(Page(1, Member(s_teacher, "Anh")));
        screen.Ask(new RoomAction(kind, s_pupil, "An"));
        _client.ClearReceivedCalls();

        Assert.True(await screen.ConfirmAsync().ConfigureAwait(true));

        _ = _client.Received(1).ListMembersPageAsync(_room.RoomId, "an", 1, 50, Arg.Any<CancellationToken>());
        Assert.Equal("an", screen.MemberQuery);
        Assert.Equal([s_teacher], screen.Members.Select(static m => m.MemberId));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task NobodyCanBeAdded_ToAnAutomaticOrAClosedRoom(bool managed, bool closed)
    {
        this.Members(total: 0);
        using RoomsScreen screen = this.Screen();
        await screen.OpenAsync(_room with { IsManaged = managed, IsClosed = closed }).ConfigureAwait(true);

        screen.Pick(s_teacher);

        Assert.False(screen.CanAdd);
        Assert.Null(screen.Pending);
    }

    [Fact]
    public async Task PickingYourselfOrAMember_IsExplained_AndNothingIsAsked()
    {
        this.Members(total: 1, Member(s_pupil, "An"));
        using RoomsScreen screen = this.Screen();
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
        this.Members(total: 1, Member(s_pupil, "An"));
        this.Lists(total: 1, _room with { OwnerCount = 1 });
        _ = _client.SetRoleAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        using RoomsScreen screen = this.Screen();
        await screen.LoadAsync().ConfigureAwait(true);
        await screen.OpenAsync(_room).ConfigureAwait(true);
        screen.Ask(new RoomAction(RoomActionKind.AppointOwner, s_pupil, "An"));
        _client.ClearReceivedCalls();

        Assert.True(await screen.ConfirmAsync().ConfigureAwait(true));

        _ = _client.Received(1).SetRoleAsync(_room.RoomId, s_pupil, RoomMemberRole.Owner, Arg.Any<CancellationToken>());
        _ = _client.ReceivedWithAnyArgs(1).ListMembersPageAsync(default, default!, default, default, default);
        Assert.Null(screen.Pending);
        Assert.Equal(1, screen.Selected!.OwnerCount);
        Assert.Equal(1, Assert.Single(screen.Rooms).OwnerCount);
    }

    [Fact]
    public async Task Closing_ShowsTheRoomClosed_WithoutReadingTheMembersAgain()
    {
        this.Members(total: 0);
        this.Lists(total: 1, _room with { IsClosed = true });
        _ = _client.SetClosedAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        using RoomsScreen screen = this.Screen();
        await screen.OpenAsync(_room).ConfigureAwait(true);
        screen.Ask(new RoomAction(RoomActionKind.Close, Guid.Empty, _room.Name));
        _client.ClearReceivedCalls();

        Assert.True(await screen.ConfirmAsync().ConfigureAwait(true));

        _ = _client.Received(1).SetClosedAsync(_room.RoomId, true, Arg.Any<CancellationToken>());
        _ = _client.DidNotReceiveWithAnyArgs().ListMembersPageAsync(default, default!, default, default, default);
        Assert.True(screen.Selected!.IsClosed);
    }

    [Theory]
    [InlineData(OpStatus.Forbidden, "Rooms_Error_Forbidden")]
    [InlineData(OpStatus.NotFound, "Rooms_Error_Gone")]
    public async Task RefusedChange_StaysOnTheQuestion_InWords(OpStatus status, string key)
    {
        this.Members(total: 0);
        this.Lists(total: 1, _room);
        _ = _client.SetClosedAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(status));
        using RoomsScreen screen = this.Screen();
        await screen.OpenAsync(_room).ConfigureAwait(true);
        screen.Ask(new RoomAction(RoomActionKind.Close, Guid.Empty, _room.Name));

        Assert.False(await screen.ConfirmAsync().ConfigureAwait(true));

        Assert.Equal(key, screen.ActionErrorKey);
        Assert.NotNull(screen.Pending);
    }

    [Fact]
    public async Task TheQuestion_NamesThePersonFoundByTheSearch()
    {
        this.Members(total: 0);
        _ = _directory.SearchOrganizationMembersAsync(default!, default, default!, default, default)
            .ReturnsForAnyArgs(Task.FromResult(new MemberSearchSnapshot(OpStatus.Ok, [new(s_teacher, "Bình", "b@nx.vn")], false, string.Empty, Guid.Empty)));
        using RoomsScreen screen = this.Screen();
        await screen.OpenAsync(_room).ConfigureAwait(true);
        await screen.Search.OpenAsync("bi").ConfigureAwait(true);

        screen.Pick(s_teacher);

        Assert.Equal("Bình", screen.Pending!.Name);
    }

    private static AdministeredRoomSnapshot Room(string name)
        => new(Guid.CreateVersion7(), RoomKind.PrivateChannel, name, 2, 0, [], 1_700_000_000_000, 1_690_000_000_000, false, false, false);

    private static RoomMemberSnapshot Member(Guid id, string name, RoomMemberRole role = RoomMemberRole.Member)
        => new(id, name, role, Guid.Empty);

    // Both the numbered list and the read of one room by its name after a change.
    private void Lists(int total, params AdministeredRoomSnapshot[] rooms)
    {
        _ = _client.ListRoomsPageAsync(default!, default, default, default, default, default, default, default)
            .ReturnsForAnyArgs(RoomsPage(total, rooms));
        _ = _client.ListRoomsAsync(default!, default, default, default, default, default)
            .ReturnsForAnyArgs(RoomsPage(total, rooms));
    }

    private void Members(int total, params RoomMemberSnapshot[] members)
        => _ = _client.ListMembersPageAsync(default, default!, default, default, default).ReturnsForAnyArgs(Page(total, members));

    [Theory]
    [InlineData(RoomKind.PrivateChannel, RoomActionKind.AddMember, true)]
    [InlineData(RoomKind.PrivateChannel, RoomActionKind.AppointOwner, true)]
    [InlineData(RoomKind.PrivateChannel, RoomActionKind.RemoveMember, false)]
    [InlineData(RoomKind.PublicChannel, RoomActionKind.AddMember, false)]
    public async Task TheQuestion_SaysThatLaterMembersSeeOnlyNewMessages_InAPrivateChannel(RoomKind kind, RoomActionKind action, bool says)
    {
        using RoomsScreen screen = this.Screen();
        await screen.OpenAsync(_room with { Kind = kind }).ConfigureAwait(true);

        screen.Ask(new RoomAction(action, s_pupil, "An"));

        Assert.Equal(says, screen.Pending!.HidesHistoryFromLaterMembers);
    }
}
