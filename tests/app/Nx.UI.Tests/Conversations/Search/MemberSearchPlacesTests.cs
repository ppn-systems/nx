// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.ViewModels.Workspace.Composer.Dialogs;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Nx.UI.ViewModels.Workspace.Omnichannel.Assignment;
using Nx.UI.ViewModels.Workspace.Rooms.Members;
using Xunit;

namespace Nx.UI.Tests.Conversations.Search;

/// <summary>The five places that pick a colleague, over a directory longer than one page.</summary>
public sealed class MemberSearchPlacesTests
{
    public enum PlaceKind
    {
        DirectChat,
        CreateGroup,
        AddRoomMembers,
        SendContact,
        Assignment,
    }

    private static readonly Guid s_self = Guid.Parse("01930000-0000-7000-8000-00000000f001");
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000f0ff");

    /// <summary>One place reduced to what a member does with it.</summary>
    private sealed class Place
    {
        private readonly FakeTimeProvider _time = new();

        public Place(PlaceKind kind, IReadOnlyList<Guid>? assigned = null)
        {
            this.Directory = new PagedDirectory(this.Session);
            _ = this.Session.Account.Returns(Account());
            LocalizationService loc = new();
            switch (kind)
            {
                case PlaceKind.DirectChat:
                    NewDirectChatDialogViewModel direct = new(
                        this.Session,
                        loc,
                        Account,
                        (id, _) =>
                        {
                            this.Used.Add(id);
                            return Task.FromResult(true);
                        },
                        static _ => (ContactRelationshipKind.None, null),
                        static (_, _) => Task.CompletedTask,
                        static () => Task.CompletedTask,
                        _time);
                    this.Search = direct.Search;
                    this.Open = () => direct.OpenCommand.ExecuteAsync(null);
                    this.SetText = text => direct.SearchQuery = text;
                    this.Rows = () => [.. direct.Colleagues.Select(static c => c.MemberId)];
                    this.Use = () => direct.Colleagues[0].StartChatCommand.ExecuteAsync(null);
                    break;
                case PlaceKind.CreateGroup:
                    CreateGroupDialogViewModel group = new(
                        this.Session,
                        loc,
                        static () => s_self,
                        static _ => Task.FromResult<PickedMediaFile?>(null),
                        static _ => { },
                        static (_, _) => Task.CompletedTask,
                        static _ => Task.CompletedTask,
                        _time);
                    _ = this.Session.RoomDirectory.CreateChannelAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>?>(), Arg.Any<CancellationToken>())
                        .Returns(call =>
                        {
                            this.Used.AddRange(call.Arg<IReadOnlyList<Guid>?>() ?? []);
                            return Task.FromResult<ConversationRoomItem?>(null);
                        });
                    this.Search = group.Search;
                    this.Open = () => group.OpenCommand.ExecuteAsync(null);
                    this.SetText = text => group.MemberSearchQuery = text;
                    this.Rows = () => [.. group.Candidates.Select(static c => c.MemberId)];
                    this.Tick = id => group.Candidates.Single(c => c.MemberId == id).IsSelected = true;
                    this.IsTicked = id => group.Candidates.Single(c => c.MemberId == id).IsSelected;
                    this.SelectedCount = () => group.SelectedCount;
                    this.Use = () =>
                    {
                        group.Candidates[0].IsSelected = true;
                        group.Name = "Nhóm";
                        return group.ConfirmCommand.ExecuteAsync(null);
                    };
                    break;
                case PlaceKind.AddRoomMembers:
                    AddRoomMembersDialogViewModel add = new(
                        this.Session,
                        loc,
                        static () => true,
                        static () => s_room,
                        static id => new ConversationRoomItem { RoomId = id, Section = WorkspaceSection.InternalChat, Kind = ConversationKind.PublicChannel, Title = "Team" },
                        static () => s_self,
                        static () => [new ConversationMemberItem { MemberId = PagedDirectory.Id(2), DisplayName = "Người 002" }],
                        static _ => Task.CompletedTask,
                        _time);
                    _ = this.Session.RoomManagement.AddRoomMembersAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
                        .Returns(call =>
                        {
                            this.Used.AddRange(call.Arg<IReadOnlyList<Guid>>());
                            return Task.FromResult(OpStatus.Ok);
                        });
                    this.Search = add.Search;
                    this.Open = () => add.OpenCommand.ExecuteAsync(null);
                    this.SetText = text => add.SearchQuery = text;
                    this.Rows = () => [.. add.Candidates.Select(static c => c.MemberId)];
                    this.Tick = id => add.Candidates.Single(c => c.MemberId == id).IsSelected = true;
                    this.IsTicked = id => add.Candidates.Single(c => c.MemberId == id).IsSelected;
                    this.SelectedCount = () => add.SelectedCount;
                    this.CanTick = id => add.Candidates.Single(c => c.MemberId == id).CanSelect;
                    this.Use = () =>
                    {
                        add.Candidates[0].IsSelected = true;
                        return add.ConfirmCommand.ExecuteAsync(null);
                    };
                    break;
                case PlaceKind.SendContact:
                    SendContactDialogViewModel contact = new(
                        this.Session.MemberDirectory,
                        loc,
                        static () => true,
                        static () => { },
                        () => body =>
                        {
                            this.Used.AddRange(this.Directory.Members
                                .Where(m => body.Contains(m.DisplayName, StringComparison.Ordinal))
                                .Select(static m => m.MemberId));
                            return Task.CompletedTask;
                        },
                        _time);
                    this.Search = contact.Search;
                    this.Open = () => contact.OpenCommand.ExecuteAsync(null);
                    this.SetText = text => contact.SearchQuery = text;
                    this.Rows = () => [.. contact.Candidates.Select(static c => c.MemberId)];
                    this.Use = () => contact.Candidates[0].StartChatCommand.ExecuteAsync(null);
                    break;
                case PlaceKind.Assignment:
                default:
                    FakeActiveRoomContext context = new()
                    {
                        ActiveRoomId = s_room,
                        IsOmnichannelRoom = true,
                        ActiveRoom = new ConversationRoomItem
                        {
                            RoomId = s_room,
                            Section = WorkspaceSection.Omnichannel,
                            Kind = ConversationKind.ExternalCustomer,
                            Title = "Khách",
                            AssigneeMemberIds = assigned ?? [],
                        },
                    };
                    OmnichannelAssignmentViewModel assignment = new(
                        this.Session,
                        loc,
                        context,
                        Account,
                        static () => true,
                        static _ => { },
                        static _ => { },
                        static (_, _) => { },
                        time: _time);
                    _ = this.Session.CustomerConversations.SetOmnichannelAssigneesAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
                        .Returns(call =>
                        {
                            this.Used.AddRange(call.Arg<IReadOnlyList<Guid>>());
                            return Task.FromResult((OpStatus.Ok, call.Arg<IReadOnlyList<Guid>>(), string.Empty));
                        });
                    this.Assignment = assignment;
                    this.Search = assignment.Search;
                    this.Open = () =>
                    {
                        assignment.Show(context.ActiveRoom);
                        return assignment.OpenPickerCommand.ExecuteAsync(null);
                    };
                    this.SetText = text => assignment.SearchQuery = text;
                    this.Rows = () => [.. assignment.Candidates.Where(static c => c.MemberId != s_self).Select(static c => c.MemberId)];
                    this.Use = () => assignment.Candidates.First(static c => c.MemberId != s_self).SelectCommand.ExecuteAsync(null);
                    break;
            }
        }

        public IWorkspaceSession Session { get; } = TestSessions.Substitute();

        public PagedDirectory Directory { get; }

        public OmnichannelAssignmentViewModel? Assignment { get; }

        public MemberSearch Search { get; }

        public Func<Task> Open { get; }

        public Action<string> SetText { get; }

        public Func<IReadOnlyList<Guid>> Rows { get; }

        public Func<Task> Use { get; }

        public Action<Guid> Tick { get; } = static _ => { };

        public Func<Guid, bool> IsTicked { get; } = static _ => false;

        public Func<Guid, bool> CanTick { get; } = static _ => true;

        public Func<int> SelectedCount { get; } = static () => 0;

        public List<Guid> Used { get; } = [];

        public void Advance(TimeSpan by) => _time.Advance(by);

        public async Task TypeAsync(string text)
        {
            this.SetText(text);
            this.Advance(MemberSearch.Debounce);
            await this.Search.Settled.ConfigureAwait(true);
        }

        private static ServerAccountDescriptor Account() => new()
        {
            ScopeKey = "0123456789abcdef",
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "Organization",
            MemberId = s_self,
            DisplayName = "Tôi",
            EffectivePermissions = new HashSet<string>(),
        };
    }

    private static CreateGroupDialogViewModel NewGroup(IWorkspaceSession session)
        => new(
            session,
            new LocalizationService(),
            static () => s_self,
            static _ => Task.FromResult<PickedMediaFile?>(null),
            static _ => { },
            static (_, _) => Task.CompletedTask,
            static _ => Task.CompletedTask);

    [Theory]
    [InlineData(PlaceKind.DirectChat)]
    [InlineData(PlaceKind.CreateGroup)]
    [InlineData(PlaceKind.AddRoomMembers)]
    [InlineData(PlaceKind.SendContact)]
    [InlineData(PlaceKind.Assignment)]
    public async Task PersonPastThe200th_IsFoundAndUsed(PlaceKind kind)
    {
        Place place = new(kind);
        await place.Open().ConfigureAwait(true);
        Assert.DoesNotContain(PagedDirectory.Id(230), place.Rows());

        await place.TypeAsync("nguoi 230").ConfigureAwait(true);

        Assert.Equal([PagedDirectory.Id(230)], place.Rows());
        await place.Use().ConfigureAwait(true);
        Assert.Equal([PagedDirectory.Id(230)], place.Used);
    }

    [Theory]
    [InlineData(PlaceKind.DirectChat)]
    [InlineData(PlaceKind.CreateGroup)]
    [InlineData(PlaceKind.AddRoomMembers)]
    [InlineData(PlaceKind.SendContact)]
    [InlineData(PlaceKind.Assignment)]
    public async Task EndOfTheList_ReadsOneMorePage(PlaceKind kind)
    {
        Place place = new(kind);
        await place.Open().ConfigureAwait(true);
        Assert.Equal(PagedDirectory.PageSize, place.Rows().Count);

        await place.Search.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(PagedDirectory.PageSize * 2, place.Rows().Count);
        Assert.Equal(PagedDirectory.Id(60), place.Rows()[^1]);
        Assert.Equal(2, place.Directory.Requests.Count);
    }

    [Theory]
    [InlineData(PlaceKind.DirectChat)]
    [InlineData(PlaceKind.CreateGroup)]
    [InlineData(PlaceKind.AddRoomMembers)]
    [InlineData(PlaceKind.SendContact)]
    [InlineData(PlaceKind.Assignment)]
    public async Task LateAnswerToAnOldText_IsDropped(PlaceKind kind)
    {
        Place place = new(kind);
        await place.Open().ConfigureAwait(true);
        TaskCompletionSource held = place.Directory.Hold("nguoi 1");
        place.SetText("nguoi 1");
        place.Advance(MemberSearch.Debounce);
        await place.Directory.Requested("nguoi 1").ConfigureAwait(true);
        Task old = place.Search.Settled;

        await place.TypeAsync("nguoi 230").ConfigureAwait(true);
        held.SetResult();
        await old.ConfigureAwait(true);

        Assert.Equal([PagedDirectory.Id(230)], place.Rows());
        Assert.False(place.Search.IsLoading);
    }

    [Theory]
    [InlineData(PlaceKind.DirectChat)]
    [InlineData(PlaceKind.CreateGroup)]
    [InlineData(PlaceKind.AddRoomMembers)]
    [InlineData(PlaceKind.SendContact)]
    [InlineData(PlaceKind.Assignment)]
    public async Task FailedSearch_IsNotReportedAsNobody_AndRetrySucceeds(PlaceKind kind)
    {
        Place place = new(kind);
        await place.Open().ConfigureAwait(true);
        place.Directory.Failing = true;

        await place.TypeAsync("nguoi 230").ConfigureAwait(true);

        Assert.True(place.Search.HasFailed);
        Assert.False(place.Search.HasNoMatches);
        Assert.False(place.Search.IsLoading);
        Assert.Empty(place.Rows());

        place.Directory.Failing = false;
        await place.Search.RetryCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(place.Search.HasFailed);
        Assert.Equal([PagedDirectory.Id(230)], place.Rows());
    }

    [Theory]
    [InlineData(PlaceKind.DirectChat)]
    [InlineData(PlaceKind.CreateGroup)]
    [InlineData(PlaceKind.AddRoomMembers)]
    [InlineData(PlaceKind.SendContact)]
    [InlineData(PlaceKind.Assignment)]
    public async Task FailedNextPage_KeepsTheRows_AndRetryReadsThatPage(PlaceKind kind)
    {
        Place place = new(kind);
        await place.Open().ConfigureAwait(true);
        place.Directory.Failing = true;

        await place.Search.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(place.Search.HasFailed);
        Assert.False(place.Search.HasNoMatches);
        Assert.Equal(PagedDirectory.PageSize, place.Rows().Count);

        place.Directory.Failing = false;
        await place.Search.RetryCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(place.Search.HasFailed);
        Assert.Equal(PagedDirectory.PageSize * 2, place.Rows().Count);
        Assert.Equal(PagedDirectory.Id(60), place.Rows()[^1]);
    }

    [Theory]
    [InlineData(OpStatus.Ok, "Người 230", false, false)]
    [InlineData(OpStatus.Ok, "Người 230", true, true)]
    [InlineData(OpStatus.Ok, "", false, false)]
    [InlineData(OpStatus.NotFound, "", false, false)]
    [InlineData(OpStatus.Unavailable, "", false, true)]
    public async Task CreateGroup_LeavesOutAPreselectedPeerWhoIsNoLongerActive(OpStatus profileStatus, string profileName, bool isActive, bool keptTicked)
    {
        Place place = new(PlaceKind.CreateGroup);
        Guid peer = isActive ? PagedDirectory.Id(230) : Guid.Parse("01930000-0000-7000-8000-00000000f0e2");
        _ = place.Session.Profile.GetMemberProfileAsync(peer, Arg.Any<CancellationToken>())
            .Returns((profileStatus, new MemberProfileModel { MemberId = peer, DisplayName = profileName, Email = "u230@example.test" }));
        CreateGroupDialogViewModel vm = NewGroup(place.Session);

        await vm.OpenWithPreselectedAsync(peer, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(keptTicked, vm.Candidates.Any(c => c.MemberId == peer && c.IsSelected));
        Assert.Equal(keptTicked ? 1 : 0, vm.SelectedCount);
    }

    [Theory]
    [InlineData(PlaceKind.DirectChat)]
    [InlineData(PlaceKind.CreateGroup)]
    [InlineData(PlaceKind.AddRoomMembers)]
    [InlineData(PlaceKind.SendContact)]
    [InlineData(PlaceKind.Assignment)]
    public async Task TypingTenLetters_SendsOneRequestAfterTheTypingStops(PlaceKind kind)
    {
        Place place = new(kind);
        await place.Open().ConfigureAwait(true);
        const string Name = "phuonglinh";

        for (int length = 1; length <= Name.Length; length++)
        {
            place.SetText(Name[..length]);
            place.Advance(TimeSpan.FromMilliseconds(150));
        }

        place.Advance(MemberSearch.Debounce);
        await place.Search.Settled.ConfigureAwait(true);

        // The first page on open, then the whole name once.
        Assert.Equal([string.Empty, Name], place.Directory.Requests);
        Assert.True(place.Search.HasNoMatches);
    }

    [Theory]
    [InlineData(PlaceKind.CreateGroup)]
    [InlineData(PlaceKind.AddRoomMembers)]
    public async Task Ticks_StayVisibleAndCountedWhenAnotherSearchHidesThem(PlaceKind kind)
    {
        Place place = new(kind);
        await place.Open().ConfigureAwait(true);
        place.Tick(PagedDirectory.Id(1));

        await place.TypeAsync("nguoi 230").ConfigureAwait(true);
        place.Tick(PagedDirectory.Id(230));
        await place.TypeAsync("nguoi 100").ConfigureAwait(true);

        Assert.Equal([PagedDirectory.Id(1), PagedDirectory.Id(230), PagedDirectory.Id(100)], place.Rows());
        Assert.True(place.IsTicked(PagedDirectory.Id(1)));
        Assert.True(place.IsTicked(PagedDirectory.Id(230)));
        Assert.False(place.IsTicked(PagedDirectory.Id(100)));
        Assert.Equal(2, place.SelectedCount());
    }

    [Fact]
    public async Task AddRoomMembers_MarksAnExistingMemberFoundByASearch()
    {
        Place place = new(PlaceKind.AddRoomMembers);
        await place.Open().ConfigureAwait(true);

        await place.TypeAsync("nguoi 002").ConfigureAwait(true);

        Assert.False(place.CanTick(PagedDirectory.Id(2)));
    }

    [Fact]
    public async Task CreateGroup_ShowsAPreselectedPersonWhoIsNotOnTheFirstPage()
    {
        Place place = new(PlaceKind.CreateGroup);
        CreateGroupDialogViewModel vm = NewGroup(place.Session);

        await vm.OpenWithPreselectedAsync(PagedDirectory.Id(230), CancellationToken.None).ConfigureAwait(true);

        AddMemberCandidateViewModel first = vm.Candidates[0];
        Assert.Equal(PagedDirectory.Id(230), first.MemberId);
        Assert.Equal("Người 230", first.DisplayName);
        Assert.True(first.IsSelected);
        Assert.Equal(1, vm.SelectedCount);
    }

    [Fact]
    public async Task Assignment_NamesAnAssigneeFromTheLookup_AndKeepsOneItCannotName()
    {
        Guid unknown = Guid.Parse("01930000-0000-7000-8000-00000000f0e1");
        Place place = new(PlaceKind.Assignment, [PagedDirectory.Id(230), unknown]);
        OmnichannelAssignmentViewModel vm = place.Assignment!;

        await place.Open().ConfigureAwait(true);
        await vm.NamesResolved.ConfigureAwait(true);

        Assert.Equal(
            ["Người 230", new LocalizationService().AgentAvailabilityUnknownMember],
            vm.AssignedAgents.Select(static a => a.DisplayName));
        Assert.True(vm.HasAssignee);
    }
}
