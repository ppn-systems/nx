// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Conversations.Labels;
using Nx.UI.ViewModels.Workspace.Filters;
using Xunit;
using static Nx.UI.Tests.Fixtures.Scenes.PictureScene;

namespace Nx.UI.Tests.Omnichannel.Inbox;

/// <summary>The filters of the customer inbox: what is asked, which answer lands, what a push does to the rows.</summary>
public sealed class InboxFilterViewModelTests
{
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-000000000002");
    private static readonly Guid s_colleague = Guid.Parse("01930000-0000-7000-8000-000000000077");

    private readonly FakeInboxClient _inbox = new();

    private static Guid Id(int number) => SectionScene.CustomerId(number);

    private static ConversationRoomItem Room(int number, Func<ConversationRoomItem, ConversationRoomItem>? change = null)
    {
        ConversationRoomItem room = new()
        {
            RoomId = Id(number),
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            Title = $"khách {number}",
            LastSeq = 1,
            LastReadSeq = 1,
            LastActivityAtUtc = SectionScene.Now.AddMinutes(-number),
        };
        return change is null ? room : change(room);
    }

    private static ConversationRoomItem Unread(int number) => Room(number, static r => r with { UnreadCount = 2 });

    private async Task<SectionScene> StartAsync(int customerRooms = 3, string[]? permissions = null, Action<SectionScene>? arrange = null)
    {
        SectionScene scene = new(1, customerRooms, 1, new SingleThreadUIDispatcher(), inbox: _inbox);
        if (permissions is not null)
        {
            _ = scene.Session.OmnichannelPermissions.Returns(Granted(permissions));
        }

        arrange?.Invoke(scene);
        await scene.Workspace.InitializeAsync().ConfigureAwait(true);
        await scene.Workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        return scene;
    }

    private static OmnichannelPermissionSet Granted(params string[] permissions)
        => OmnichannelPermissionSet.Create(new HashSet<string>(permissions));

    private static ConversationListViewModel List(SectionScene scene) => scene.Workspace.ConversationList;

    private static InboxFilterViewModel Inbox(SectionScene scene) => List(scene).Inbox;

    private static List<Guid> Rows(SectionScene scene) => [.. List(scene).Conversations.Select(static c => c.RoomId)];

    private static void Tab(SectionScene scene, ConversationFilterKind kind)
        => List(scene).FilterTabs.Single(t => t.Kind == kind).SelectCommand.Execute(null);

    private static void Phone(SectionScene scene, InboxPhoneFilter phone) => Inbox(scene).PhoneChoices[(int)phone].SelectCommand.Execute(null);

    // 0 anyone, 1 me, 2 nobody, 3 a member.
    private static void Assignee(SectionScene scene, int choice) => Inbox(scene).Assignee.Choices[choice].SelectCommand.Execute(null);

    // 0 any, 1 today, 2 week, 3 month, 4 range.
    private static void Dates(SectionScene scene, int choice) => Inbox(scene).Dates.Choices[choice].SelectCommand.Execute(null);

    private static void Push(SectionScene scene, ConversationRoomItem room)
        => scene.Session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(room);

    private static long Unix(string utc)
        => DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).ToUnixTimeMilliseconds();

    private InboxFilter Asked => _inbox.Reads[^1].Filter;

    [SingleThreadFact]
    public async Task EachFilter_ReachesTheRequest()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            Assert.Empty(_inbox.Reads);

            Tab(scene, ConversationFilterKind.Unread);
            Assert.Equal((true, false), (this.Asked.Unread, this.Asked.NotAnswered));

            Tab(scene, ConversationFilterKind.NotAnswered);
            Assert.Equal((false, true), (this.Asked.Unread, this.Asked.NotAnswered));
            Tab(scene, ConversationFilterKind.All);

            Phone(scene, InboxPhoneFilter.WithPhone);
            Assert.Equal(InboxPhoneFilter.WithPhone, this.Asked.Phone);
            Phone(scene, InboxPhoneFilter.WithoutPhone);
            Assert.Equal(InboxPhoneFilter.WithoutPhone, this.Asked.Phone);
            Phone(scene, InboxPhoneFilter.Any);

            Assignee(scene, 1);
            Assert.Equal((s_me, false), (this.Asked.AssigneeMemberId, this.Asked.Unassigned));
            Assignee(scene, 2);
            Assert.Equal((Guid.Empty, true), (this.Asked.AssigneeMemberId, this.Asked.Unassigned));
            Assignee(scene, 0);

            Dates(scene, 1);
            Assert.Equal((Unix("2026-12-18T00:00Z"), Unix("2026-12-19T00:00Z")), (this.Asked.FromUnixMs, this.Asked.ToUnixMs));
            Dates(scene, 2);
            Assert.Equal((Unix("2026-12-12T00:00Z"), Unix("2026-12-19T00:00Z")), (this.Asked.FromUnixMs, this.Asked.ToUnixMs));
            Dates(scene, 3);
            Assert.Equal((Unix("2026-11-19T00:00Z"), Unix("2026-12-19T00:00Z")), (this.Asked.FromUnixMs, this.Asked.ToUnixMs));

            // A range with no day yet is no filter.
            int before = _inbox.Reads.Count;
            Dates(scene, 4);
            Assert.False(Inbox(scene).HasChoices);
            Assert.Equal(before, _inbox.Reads.Count);
            Inbox(scene).Dates.FromDate = new DateTime(2026, 12, 10);
            Assert.Equal((Unix("2026-12-10T00:00Z"), 0L), (this.Asked.FromUnixMs, this.Asked.ToUnixMs));
            Assert.Equal(1, Inbox(scene).ChoiceCount);
        }
    }

    [SingleThreadFact]
    public async Task ARangeThatRunsBackwards_IsAskedInItsOrder()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            Dates(scene, 4);
            Inbox(scene).Dates.FromDate = new DateTime(2026, 12, 10);
            Inbox(scene).Dates.ToDate = new DateTime(2026, 12, 5);

            Assert.Equal((Unix("2026-12-05T00:00Z"), Unix("2026-12-11T00:00Z")), (this.Asked.FromUnixMs, this.Asked.ToUnixMs));
            Assert.Equal(1, Inbox(scene).ChoiceCount);
        }
    }

    [SingleThreadFact]
    public async Task AMember_IsSearched_ChosenAndSent_AndTheMemberIsNotAmongThem()
    {
        SectionScene scene = await this.StartAsync(
            permissions: [OmnichannelPermissions.Read, OmnichannelPermissions.Assign],
            arrange: static s => _ = s.Session.MemberDirectory.SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<MemberSearchCursor?>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new MemberSearchPage(
                    OpStatus.Ok,
                    [new ConversationMemberItem { MemberId = s_me, DisplayName = "Tôi" }, new ConversationMemberItem { MemberId = s_colleague, DisplayName = "Minh Anh" }],
                    null)))).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            Assignee(scene, 3);
            await Inbox(scene).Assignee.Search.Settled.ConfigureAwait(true);
            Assert.True(Inbox(scene).Assignee.IsPickingMember);
            Assert.Empty(_inbox.Reads);

            FilterChoiceViewModel only = Assert.Single(Inbox(scene).Assignee.Members);
            only.SelectCommand.Execute(null);

            Assert.Equal(s_colleague, this.Asked.AssigneeMemberId);
            Assert.Equal("Minh Anh", Inbox(scene).Assignee.Choices[3].Text);
            Assert.True(Inbox(scene).Assignee.Choices[3].IsSelected);
            Assert.False(Inbox(scene).Assignee.IsPickingMember);

            // Losing the right to assign takes the member away and reads without them.
            OmnichannelPermissionSet less = Granted(OmnichannelPermissions.Read);
            _ = scene.Session.OmnichannelPermissions.Returns(less);
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(9));
            scene.Session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(less);

            Assert.False(Inbox(scene).Assignee.CanChooseMember);
            Assert.Equal(3, Inbox(scene).Assignee.Choices.Count);
            Assert.False(Inbox(scene).HasChoices);
        }
    }

    [SingleThreadFact]
    public async Task ThreeFiltersTogether_AreAskedInOneRequest_AndCountedOnTheButton()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            Tab(scene, ConversationFilterKind.Unread);
            Phone(scene, InboxPhoneFilter.WithPhone);
            Assignee(scene, 2);
            Dates(scene, 1);

            InboxFilter asked = this.Asked;
            Assert.True(asked.Unread && asked.Unassigned);
            Assert.Equal(InboxPhoneFilter.WithPhone, asked.Phone);
            Assert.NotEqual(0L, asked.FromUnixMs);
            Assert.Equal(3, Inbox(scene).ChoiceCount);
            Assert.Equal("Lọc, đang chọn 3", Inbox(scene).ButtonName);

            Inbox(scene).ClearCommand.Execute(null);

            Assert.False(Inbox(scene).HasChoices);
            Assert.Equal("Lọc", Inbox(scene).ButtonName);
            Assert.Equal(ConversationFilterKind.Unread, List(scene).ActiveFilter);
            Assert.Equal((InboxPhoneFilter.Any, false, 0L), (this.Asked.Phone, this.Asked.Unassigned, this.Asked.FromUnixMs));
        }
    }

    [SingleThreadFact]
    public async Task TheAnswerOfAnOlderWish_DoesNotLand()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            TaskCompletionSource held = new();
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(7));
            _inbox.Hold = held;
            Assignee(scene, 1);
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(8));
            Assignee(scene, 2);
            Assert.Equal([Id(8)], Rows(scene));

            held.SetResult();
            await Task.Yield();

            Assert.Equal([Id(8)], Rows(scene));
        }
    }

    [SingleThreadFact]
    public async Task APushBetweenRequestAndAnswer_WinsOverTheAnswer()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            TaskCompletionSource held = new();
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Unread(7), Unread(8));
            _inbox.Hold = held;
            Tab(scene, ConversationFilterKind.Unread);

            // Read meanwhile: 7 no longer matches, 6 newly does.
            Push(scene, Room(7));
            Push(scene, Unread(6));
            held.SetResult();
            await UntilAsync(() => Rows(scene).Contains(Id(8))).ConfigureAwait(true);

            Assert.Equal([Id(6), Id(8)], Rows(scene));
        }
    }

    [SingleThreadFact]
    public async Task AConversationThatStopsMatching_Leaves_ButTheOneOnScreenStaysUntilAnotherIsOpened()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Unread(0), Unread(1), Unread(2));
            Tab(scene, ConversationFilterKind.Unread);
            await scene.Workspace.SelectRoomAsync(Id(1)).ConfigureAwait(true);

            Push(scene, Room(0));
            Push(scene, Room(1));

            Assert.Equal([Id(1), Id(2)], Rows(scene));

            await scene.Workspace.SelectRoomAsync(Id(2)).ConfigureAwait(true);

            Assert.Equal([Id(2)], Rows(scene));
        }
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APushedConversation_ThatMatches_IsInsertedByTime_OrMovedUp(bool known)
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Unread(1), Unread(5));
            Tab(scene, ConversationFilterKind.Unread);

            ConversationRoomItem pushed = Unread(known ? 5 : 9) with { LastActivityAtUtc = SectionScene.Now.AddMinutes(1) };
            Push(scene, pushed);

            Assert.Equal(known ? [Id(5), Id(1)] : [Id(9), Id(1), Id(5)], Rows(scene));
        }
    }

    [SingleThreadFact]
    public async Task APushedConversation_BelowTheRowsRead_WaitsForItsPage()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Answer = static (_, _) => new InboxPage(OpStatus.Ok, [Unread(1)], new InboxKey(Id(1), 5));
            Tab(scene, ConversationFilterKind.Unread);

            Push(scene, Unread(30));

            Assert.Equal([Id(1)], Rows(scene));
        }
    }

    [SingleThreadFact]
    public async Task APush_UnderAFilterOnlyTheServerCanDecide_IsReadAgain_AtMostOnceInTwoSeconds()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(1), Room(2));
            Tab(scene, ConversationFilterKind.NotAnswered);
            _ = Assert.Single(_inbox.Reads);

            // A conversation the server did not list is not added by the device.
            Push(scene, Unread(9));
            Push(scene, Unread(9));
            Assert.Equal([Id(1), Id(2)], Rows(scene));
            _ = Assert.Single(_inbox.Reads);

            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(2));
            scene.Time.Advance(TimeSpan.FromSeconds(2));
            await UntilAsync(() => _inbox.Reads.Count == 2).ConfigureAwait(true);
            await UntilAsync(() => Rows(scene).SequenceEqual([Id(2)])).ConfigureAwait(true);

            // The next push waits for the two seconds after that re-read.
            Push(scene, Unread(9));
            scene.Time.AssertNoTimerFires(TimeSpan.FromSeconds(1));
            Assert.Equal(2, _inbox.Reads.Count);
            scene.Time.Advance(TimeSpan.FromSeconds(1));
            await UntilAsync(() => _inbox.Reads.Count == 3).ConfigureAwait(true);

            // Up to just short of the numbers' own timer: nothing more was pushed, so nothing more is read.
            scene.Time.AssertNoTimerFires(TimeSpan.FromSeconds(5.9));
            Assert.Equal(3, _inbox.Reads.Count);
        }
    }

    [SingleThreadFact]
    public async Task ARereadThatDropsTheConversationOnScreen_KeepsItUntilAnotherIsOpened()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(0), Room(1), Room(2));
            Tab(scene, ConversationFilterKind.NotAnswered);
            await scene.Workspace.SelectRoomAsync(Id(1)).ConfigureAwait(true);

            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(0), Room(2));
            scene.Time.Advance(TimeSpan.FromSeconds(3));
            Push(scene, Room(1));
            await UntilAsync(() => _inbox.Reads.Count == 2).ConfigureAwait(true);

            Assert.Equal([Id(0), Id(1), Id(2)], Rows(scene));

            await scene.Workspace.SelectRoomAsync(Id(2)).ConfigureAwait(true);

            Assert.Equal([Id(0), Id(2)], Rows(scene));
        }
    }

    [SingleThreadFact]
    public async Task Paging_ReadsOnAfterTheKey_ShowsNoneTwice_AndReadsAsManyAgain()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            InboxKey key = new(Id(2), 42);
            _inbox.Answer = (_, after) => after is null
                ? new InboxPage(OpStatus.Ok, [Room(1), Room(2)], key)
                : FakeInboxClient.Page(Room(2), Room(3));
            Tab(scene, ConversationFilterKind.NotAnswered);

            await Inbox(scene).LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(key, _inbox.Reads[^1].After);
            Assert.Equal([Id(1), Id(2), Id(3)], Rows(scene));

            await Inbox(scene).LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(2, _inbox.Reads.Count);

            // Read again from the top: page by page until as many rows as were held.
            scene.Time.Advance(TimeSpan.FromSeconds(5));
            Push(scene, Room(1));
            await UntilAsync(() => _inbox.Reads.Count == 4).ConfigureAwait(true);
            Assert.Equal((null, key), (_inbox.Reads[2].After, _inbox.Reads[3].After));
        }
    }

    [SingleThreadFact]
    public async Task APageOfAnOlderWish_NeverLands()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Answer = static (_, after) => after is null
                ? new InboxPage(OpStatus.Ok, [Room(1)], new InboxKey(Id(1), 1))
                : FakeInboxClient.Page(Room(7));
            Assignee(scene, 1);
            TaskCompletionSource held = new();
            _inbox.Hold = held;
            Task more = Inbox(scene).LoadMoreCommand.ExecuteAsync(null);
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(8));
            Assignee(scene, 2);

            held.SetResult();
            await more.ConfigureAwait(true);

            Assert.Equal([Id(8)], Rows(scene));
        }
    }

    [SingleThreadFact]
    public async Task UntilTheServerAnswers_WhatTheDeviceCanDecideShows_AndStaysWithARetryWithoutAnAnswer()
    {
        SectionScene scene = await this.StartAsync(arrange: static s => s.Rooms[s.Rooms.FindIndex(r => r.RoomId == Id(1))] = Unread(1)).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            TaskCompletionSource held = new();
            _inbox.Answer = static (_, _) => FakeInboxClient.Failed();
            _inbox.Hold = held;
            Tab(scene, ConversationFilterKind.Unread);

            Assert.Equal([Id(1)], Rows(scene));
            Assert.False(Inbox(scene).HasStrip);

            held.SetResult();
            await UntilAsync(() => Inbox(scene).HasStrip).ConfigureAwait(true);
            Assert.Equal([Id(1)], Rows(scene));
            Assert.Equal(ConversationListEmptyState.None, List(scene).EmptyState);

            // After a failure the end of the list asks nothing by itself.
            await Inbox(scene).LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);
            _ = Assert.Single(_inbox.Reads);

            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Unread(5));
            await Inbox(scene).RetryCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.False(Inbox(scene).HasStrip);
            Assert.Equal([Id(5)], Rows(scene));
        }
    }

    [SingleThreadFact]
    public async Task WithNothingToShow_TheEmptyStateSaysThereIsNoAnswer_AndItsRetryAsksAgain()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            TaskCompletionSource held = new();
            _inbox.Answer = static (_, _) => FakeInboxClient.Failed();
            _inbox.Hold = held;
            Tab(scene, ConversationFilterKind.NotAnswered);
            Assert.Empty(Rows(scene));
            Assert.Equal(ConversationListEmptyState.Loading, List(scene).EmptyState);

            held.SetResult();
            await UntilAsync(() => List(scene).EmptyState == ConversationListEmptyState.LoadFailed).ConfigureAwait(true);
            Assert.False(Inbox(scene).HasStrip);

            _inbox.Answer = static (_, _) => FakeInboxClient.Page();
            await List(scene).RetryLoadCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(2, _inbox.Reads.Count);
            Assert.Equal(ConversationListEmptyState.NothingMatches, List(scene).EmptyState);

            List(scene).ClearListFiltersCommand.Execute(null);

            Assert.Equal(ConversationFilterKind.All, List(scene).ActiveFilter);
            Assert.Equal(3, Rows(scene).Count);
        }
    }

    [SingleThreadFact]
    public async Task ClearingTheEmptyState_AlsoTakesThePanelsChoicesAway()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            Phone(scene, InboxPhoneFilter.WithPhone);
            Assert.Equal(ConversationListEmptyState.NothingMatches, List(scene).EmptyState);

            List(scene).ClearListFiltersCommand.Execute(null);

            Assert.False(Inbox(scene).HasChoices);
            Assert.Equal(3, Rows(scene).Count);
        }
    }

    [SingleThreadFact]
    public async Task TheRowsKeepTheServersOrder_PinnedOnesToo_AndTheSearchBoxNarrowsThem()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(8), Room(7, static r => r with { IsPinned = true }), Room(9));
            Tab(scene, ConversationFilterKind.NotAnswered);
            Assert.Equal([Id(8), Id(7), Id(9)], Rows(scene));

            List(scene).SearchQuery = "khách 9";

            Assert.Equal([Id(9)], Rows(scene));
            _ = Assert.Single(_inbox.Reads);
        }
    }

    [SingleThreadFact]
    public async Task WhatAFilterReads_StaysWithTheFilter()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            int unread = List(scene).OmnichannelUnreadTotal;
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Unread(20));
            Tab(scene, ConversationFilterKind.Unread);

            Assert.Equal([Id(20)], Rows(scene));
            Assert.Equal(unread, List(scene).OmnichannelUnreadTotal);

            Tab(scene, ConversationFilterKind.All);

            Assert.DoesNotContain(Id(20), Rows(scene));
        }
    }

    [SingleThreadFact]
    public async Task OpeningARowTheListDoesNotHold_AsksForTheConversation()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _ = scene.Session.CustomerConversations.MakeOmnichannelConversationKnownAsync(Id(20), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<(OpStatus, ConversationRoomItem?)>((OpStatus.Ok, Room(20))));
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(20));
            Tab(scene, ConversationFilterKind.NotAnswered);

            List(scene).SelectedConversation = List(scene).Conversations[0];

            await UntilAsync(() => scene.Workspace.Room.ActiveRoomId == Id(20)).ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task AGoneConversation_LeavesTheRows_AlsoWhenTheAnswerStillNamesIt()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(7), Room(8));
            Assignee(scene, 1);
            scene.Session.CustomerConversations.OmnichannelConversationGone += Raise.Event<Action<Guid>>(Id(7));
            Assert.Equal([Id(8)], Rows(scene));

            TaskCompletionSource held = new();
            _inbox.Hold = held;
            Assignee(scene, 2);
            scene.Session.CustomerConversations.OmnichannelConversationGone += Raise.Event<Action<Guid>>(Id(7));
            held.SetResult();
            await UntilAsync(() => Rows(scene).SequenceEqual([Id(8)])).ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task AReconnect_ReadsTheRowsAndTheNumbersAgain()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            Assignee(scene, 1);
            int reads = _inbox.Reads.Count;
            int totals = _inbox.TotalReads;
            scene.Time.Advance(TimeSpan.FromSeconds(15));

            // The list's own reload never answers: only the reconnect can ask.
            _ = scene.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(new TaskCompletionSource<IReadOnlyList<ConversationRoomItem>>().Task);
            ISessionConnectionWorkspaceSession connection = scene.Session;
            connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Reconnecting);
            connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);

            await UntilAsync(() => _inbox.Reads.Count > reads && _inbox.TotalReads > totals).ConfigureAwait(true);
        }
    }

    [SingleThreadTheory]
    [InlineData("me", "0")]
    [InlineData("nobody", "2")]
    [InlineData("week", "2,1")]
    [InlineData("from", "2,1")]
    [InlineData("to", "0")]
    public async Task UntilTheServerAnswers_TheDeviceRowsAreNarrowedByEachChoice_NewestFirst(string choice, string expected)
    {
        SectionScene scene = await this.StartAsync(arrange: static s =>
        {
            s.Rooms[s.Rooms.FindIndex(r => r.RoomId == Id(0))] = Room(0, static r => r with { AssigneeMemberIds = [s_me], LastActivityAtUtc = SectionScene.Now.AddDays(-40) });
            s.Rooms[s.Rooms.FindIndex(r => r.RoomId == Id(1))] = Room(1, static r => r with { AssigneeMemberIds = [s_colleague] });
            s.Rooms[s.Rooms.FindIndex(r => r.RoomId == Id(2))] = Room(2, static r => r with { LastActivityAtUtc = SectionScene.Now });
        }).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Hold = new TaskCompletionSource();
            switch (choice)
            {
                case "me":
                    Assignee(scene, 1);
                    break;
                case "nobody":
                    Assignee(scene, 2);
                    break;
                case "week":
                    Dates(scene, 2);
                    break;
                default:
                    Dates(scene, 4);
                    _inbox.Hold = new TaskCompletionSource();
                    if (choice == "from")
                    {
                        Inbox(scene).Dates.FromDate = SectionScene.Now.UtcDateTime.Date.AddDays(-2);
                    }
                    else
                    {
                        Inbox(scene).Dates.ToDate = SectionScene.Now.UtcDateTime.Date.AddDays(-10);
                    }

                    break;
            }

            ArgumentNullException.ThrowIfNull(expected);
            Assert.Equal(expected.Split(',').Select(static n => Id(int.Parse(n, CultureInfo.InvariantCulture))), Rows(scene));
        }
    }

    [SingleThreadFact]
    public async Task APushThatWasGoneBeforeTheAnswer_DoesNotReturnWithIt()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(8));
            TaskCompletionSource held = new();
            _inbox.Hold = held;
            Assignee(scene, 2);
            Push(scene, Room(9));
            scene.Session.CustomerConversations.OmnichannelConversationGone += Raise.Event<Action<Guid>>(Id(9));
            held.SetResult();

            await UntilAsync(() => Rows(scene).Contains(Id(8))).ConfigureAwait(true);
            Assert.DoesNotContain(Id(9), Rows(scene));
        }
    }

    [SingleThreadFact]
    public async Task AFailedNextPage_IsAskedAgainOnlyByRetry_AfterTheSameKey()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            InboxKey key = new(Id(2), 42);
            _inbox.Answer = (_, after) => after is null ? new InboxPage(OpStatus.Ok, [Room(1)], key) : FakeInboxClient.Failed();
            Assignee(scene, 1);
            await Inbox(scene).LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);

            await Inbox(scene).LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(2, _inbox.Reads.Count);

            await Inbox(scene).RetryCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(3, _inbox.Reads.Count);
            Assert.Equal(key, _inbox.Reads[^1].After);
        }
    }

    [SingleThreadFact]
    public async Task AnotherWish_CancelsTheRereadThatWasWaiting()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            Phone(scene, InboxPhoneFilter.WithPhone);
            Push(scene, Unread(0));
            Phone(scene, InboxPhoneFilter.WithoutPhone);

            scene.Time.AssertNoTimerFires(TimeSpan.FromSeconds(5));

            Assert.Equal(2, _inbox.Reads.Count);
        }
    }

    [SingleThreadFact]
    public async Task WithTheLongestWaitingFirst_ANewMessageDoesNotMoveTheRowUp()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(2), Room(1));
            Tab(scene, ConversationFilterKind.NotAnswered);

            Push(scene, Room(1, static r => r with { LastActivityAtUtc = SectionScene.Now.AddMinutes(5) }));

            Assert.Equal([Id(2), Id(1)], Rows(scene));
        }
    }

    [SingleThreadFact]
    public async Task AMarkerOfARowTheListDoesNotHold_ChangesItsRow()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Unread(7), Unread(8));
            Tab(scene, ConversationFilterKind.Unread);

            _inbox.Change(Unread(7) with { IsPinned = true });
            Assert.True(List(scene).Conversations[0].IsPinned);

            _inbox.Change(Room(7));
            Assert.Equal([Id(8)], Rows(scene));
        }
    }

    [SingleThreadFact]
    public async Task ARowReadOnThisDevice_LeavesTheUnreadRows()
    {
        SectionScene scene = await this.StartAsync(arrange: static s =>
        {
            s.Rooms[s.Rooms.FindIndex(r => r.RoomId == Id(1))] = Unread(1);
            _ = s.Session.MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        }).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Unread(1), Unread(8));
            Tab(scene, ConversationFilterKind.Unread);
            Assert.Equal([Id(1), Id(8)], Rows(scene));

            await List(scene).MarkAllConversationsReadCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal([Id(8)], Rows(scene));
        }
    }

    [SingleThreadFact]
    public async Task APushDuringARead_BelowTheLastRowRead_WaitsForItsPage()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            static ConversationRoomItem At(int number, int minutes) => Room(number, r => r with { LastActivityAtUtc = SectionScene.Now.AddMinutes(-minutes) });
            InboxKey key = new(Id(21), 1);
            _inbox.Answer = (_, after) => after is null
                ? new InboxPage(OpStatus.Ok, [At(20, 1), At(21, 2)], key)
                : FakeInboxClient.Page(At(30, 3), At(40, 4));
            TaskCompletionSource held = new();
            _inbox.Hold = held;
            Assignee(scene, 2);
            Push(scene, At(40, 4));
            held.SetResult();
            await UntilAsync(() => Rows(scene).Contains(Id(21))).ConfigureAwait(true);

            await Inbox(scene).LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal([Id(20), Id(21), Id(30), Id(40)], Rows(scene));
        }
    }

    [SingleThreadFact]
    public async Task TheRowOnScreen_ThatALaterPageLists_StaysWhenAnotherIsOpened()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            InboxKey key = new(Id(20), 1);
            bool pushedDown = false;
            _inbox.Answer = (_, after) => after is not null
                ? FakeInboxClient.Page(Room(21), Room(1), Room(22))
                : new InboxPage(OpStatus.Ok, pushedDown ? [Room(5), Room(20), Room(23)] : [Room(5), Room(1), Room(20)], key);
            Phone(scene, InboxPhoneFilter.WithPhone);
            scene.Workspace.Room.ActiveRoomId = Id(1);

            pushedDown = true;
            scene.Time.Advance(TimeSpan.FromSeconds(3));
            Push(scene, Room(5));
            await UntilAsync(() => _inbox.Reads.Count == 2).ConfigureAwait(true);
            await Inbox(scene).LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal([Id(5), Id(20), Id(23), Id(21), Id(1), Id(22)], Rows(scene));

            scene.Workspace.Room.ActiveRoomId = Id(20);

            Assert.Equal([Id(5), Id(20), Id(23), Id(21), Id(1), Id(22)], Rows(scene));
        }
    }

    [SingleThreadFact]
    public async Task ACountThatAnswersAfterTheRightWentAway_IsNotShown()
    {
        _inbox.Totals = new InboxTotals(OpStatus.Ok, 4, 5, 6);
        TaskCompletionSource held = new();
        _inbox.HoldTotals = held;
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            Assert.Equal(1, _inbox.TotalReads);
            OmnichannelPermissionSet none = Granted();
            _ = scene.Session.OmnichannelPermissions.Returns(none);
            scene.Session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(none);

            held.SetResult();
            await Task.Yield();

            Assert.DoesNotContain(List(scene).FilterTabs, static t => t.HasCount);
        }
    }

    [SingleThreadFact]
    public async Task TheGapBetweenRereads_GrowsWithThePagesShown()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            InboxKey key = new(Id(2), 1);
            _inbox.Answer = (_, after) => after is null
                ? new InboxPage(OpStatus.Ok, [Room(1), Room(2)], key)
                : FakeInboxClient.Page(Room(3));
            Tab(scene, ConversationFilterKind.NotAnswered);
            await Inbox(scene).LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(2, _inbox.Reads.Count);

            Push(scene, Room(1));
            scene.Time.AssertNoTimerFires(TimeSpan.FromSeconds(3.9));
            Assert.Equal(2, _inbox.Reads.Count);

            scene.Time.Advance(TimeSpan.FromSeconds(0.2));
            await UntilAsync(() => _inbox.Reads.Count == 4).ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task ARowTheListDoesNotHold_CanStillBePinned()
    {
        SectionScene scene = await this.StartAsync(permissions: [OmnichannelPermissions.Read, OmnichannelPermissions.Assign]).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(7, static r => r with { ExternalChannel = ChannelKind.ZaloPersonal }));
            Assignee(scene, 1);

            await List(scene).ToggleConversationPinCommand.ExecuteAsync(Id(7)).ConfigureAwait(true);

            _ = await scene.Session.Received(1)
                .SetRoomPreferenceAsync(Id(7), true, Arg.Any<long>(), false, Arg.Any<CancellationToken>())
                .ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task ADisposedWorkspace_AsksNothingMore()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        Phone(scene, InboxPhoneFilter.WithPhone);
        Push(scene, Unread(0));
        int reads = _inbox.Reads.Count;
        int totals = _inbox.TotalReads;

        await scene.DisposeAsync().ConfigureAwait(true);
        scene.Time.AssertNoTimerFires(TimeSpan.FromSeconds(30));

        Assert.Equal((reads, totals), (_inbox.Reads.Count, _inbox.TotalReads));
    }

    [SingleThreadFact]
    public async Task AnotherLanguage_RenamesTheChoices()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            scene.Workspace.L.Locale = AppLocale.English;

            Assert.Equal("Me", Inbox(scene).Assignee.Choices[1].Text);
        }
    }

    [SingleThreadFact]
    public async Task TheNumbers_AreReadWhenTheSectionOpens_ShownCapped_AndAtMostOnceInTenSeconds()
    {
        _inbox.Totals = new InboxTotals(OpStatus.Ok, 120, 3, 4);
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            Assert.Equal(1, _inbox.TotalReads);
            Assert.Equal(
                [string.Empty, "3", "99+"],
                List(scene).FilterTabs.Select(static t => t.CountText));
            Assert.Equal("Chưa trả lời 99+", List(scene).FilterTabs[2].Name);
            Assert.Equal("Chưa ai · 4", Inbox(scene).Assignee.Choices[2].Text);

            Push(scene, Unread(0));
            Push(scene, Unread(0));
            Assert.Equal(1, _inbox.TotalReads);

            _inbox.Totals = new InboxTotals(OpStatus.Ok, 0, 8, 0);
            scene.Time.Advance(TimeSpan.FromSeconds(10));
            await UntilAsync(() => _inbox.TotalReads == 2 && List(scene).FilterTabs[1].CountText == "8").ConfigureAwait(true);
            Assert.False(List(scene).FilterTabs[2].HasCount);
        }
    }

    [SingleThreadFact]
    public async Task TheNumbers_AreNotReadOutOfView_AndReadOnceBackInView()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            scene.Workspace.Navigation.IsInView = false;
            scene.Time.Advance(TimeSpan.FromSeconds(30));
            Push(scene, Unread(0));
            Assert.Equal(1, _inbox.TotalReads);

            scene.Workspace.Navigation.IsInView = true;
            Assert.Equal(2, _inbox.TotalReads);

            await scene.Workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            scene.Time.Advance(TimeSpan.FromSeconds(30));
            Push(scene, Unread(0));
            Assert.Equal(2, _inbox.TotalReads);
        }
    }

    [SingleThreadFact]
    public async Task LeavingTheSection_ClearsEveryFilter()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(7));
            Tab(scene, ConversationFilterKind.Unread);
            Phone(scene, InboxPhoneFilter.WithPhone);
            Dates(scene, 4);
            Inbox(scene).Dates.FromDate = new DateTime(2026, 12, 1);

            await scene.Workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            Assert.DoesNotContain(Id(7), Rows(scene));
            await scene.Workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

            Assert.Equal(ConversationFilterKind.All, List(scene).ActiveFilter);
            Assert.False(Inbox(scene).HasChoices);
            Assert.Null(Inbox(scene).Dates.FromDate);
            Assert.False(Inbox(scene).Dates.IsRange);
            Assert.DoesNotContain(Id(7), Rows(scene));
        }
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LosingTheRightToRead_ClosesTheFilter_AndNothingOfItsRowsRemains(bool refusedByTheServer)
    {
        _inbox.Totals = new InboxTotals(OpStatus.Ok, 4, 5, 6);
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(7));
            Tab(scene, ConversationFilterKind.Unread);
            Phone(scene, InboxPhoneFilter.WithPhone);

            if (refusedByTheServer)
            {
                _inbox.Answer = static (_, _) => new InboxPage(OpStatus.Forbidden, [], null);
                Phone(scene, InboxPhoneFilter.WithoutPhone);
            }
            else
            {
                OmnichannelPermissionSet none = Granted();
                _ = scene.Session.OmnichannelPermissions.Returns(none);
                scene.Session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(none);
            }

            Assert.Equal(ConversationFilterKind.All, List(scene).ActiveFilter);
            Assert.False(Inbox(scene).HasChoices);
            Assert.DoesNotContain(Id(7), Rows(scene));
            Assert.Equal(refusedByTheServer, Inbox(scene).IsOffered);
            Assert.DoesNotContain(List(scene).FilterTabs, static t => t.HasCount);
        }
    }

    [SingleThreadFact]
    public async Task LosingTheCustomerRights_LeavesTheTeamChatsTabAlone()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            await scene.Workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            Tab(scene, ConversationFilterKind.Unread);
            OmnichannelPermissionSet none = Granted();
            _ = scene.Session.OmnichannelPermissions.Returns(none);

            scene.Session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(none);

            Assert.Equal(ConversationFilterKind.Unread, List(scene).ActiveFilter);
        }
    }

    [SingleThreadFact]
    public async Task WithheldCustomerConversations_CloseTheFilter()
    {
        SectionScene scene = await this.StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _inbox.Answer = static (_, _) => FakeInboxClient.Page(Room(7));
            Assignee(scene, 1);
            ICustomerAccessWorkspaceSession access = scene.Session;
            _ = access.IsCustomerAccessWithheld.Returns(true);

            access.CustomerAccessChanged += Raise.Event<Action<bool>>(true);

            Assert.False(Inbox(scene).HasChoices);
            Assert.Empty(Rows(scene));
        }
    }

    [SingleThreadFact]
    public async Task AnEleventhTag_IsRefusedWithAWord_AndNeverSent()
    {
        List<ConversationLabelItem> tags = [.. Enumerable.Range(0, 11).Select(static i => new ConversationLabelItem
        {
            LabelId = Guid.Parse($"01930000-0000-7000-8000-0000000093{i:D2}"),
            Name = $"thẻ {i}",
            SortOrder = i,
        })];
        SectionScene scene = await this.StartAsync(arrange: s => _ = s.Session.Tags.LoadLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>(tags))).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            ConversationLabelManagerViewModel labels = List(scene).OmnichannelLabels;
            await UntilAsync(() => labels.Items.Count == 11).ConfigureAwait(true);
            for (int i = 0; i < ComposerLimits.MaxInboxTags; i++)
            {
                labels.Items[i].IsFilterChecked = true;
            }

            Assert.Equal(10, this.Asked.TagIds.Count);
            Assert.Equal(10, Inbox(scene).ChoiceCount);
            Assert.False(Inbox(scene).HasTagNotice);
            int reads = _inbox.Reads.Count;

            labels.Items[10].IsFilterChecked = true;

            Assert.False(labels.Items[10].IsFilterChecked);
            Assert.Equal("Chỉ chọn được 10 thẻ", Inbox(scene).TagNotice);
            Assert.Equal(reads, _inbox.Reads.Count);

            labels.Items[0].IsFilterChecked = false;
            Assert.False(Inbox(scene).HasTagNotice);
            Assert.Equal(9, this.Asked.TagIds.Count);
        }
    }

    [SingleThreadFact]
    public async Task UntilTheServerAnswers_TagsAreDecidedByWhatTheTagsName()
    {
        Guid tag = Guid.Parse("01930000-0000-7000-8000-000000009301");
        SectionScene scene = await this.StartAsync(arrange: s => _ = s.Session.Tags.LoadLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([new() { LabelId = tag, Name = "VIP", RoomIds = [Id(2)] }]))).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            await UntilAsync(() => List(scene).OmnichannelLabels.Items.Count == 1).ConfigureAwait(true);
            _inbox.Hold = new TaskCompletionSource();

            List(scene).OmnichannelLabels.Items[0].IsFilterChecked = true;

            Assert.Equal([Id(2)], Rows(scene));
            Assert.Equal([tag], this.Asked.TagIds);
        }
    }

    [SingleThreadTheory]
    [InlineData("2026-03-29", "2026-03-28T23:00Z", "2026-03-29T22:00Z")]
    [InlineData("2026-10-25", "2026-10-24T22:00Z", "2026-10-25T23:00Z")]
    public async Task ADayTheClocksChange_IsStillOneWholeDay(string day, string from, string to)
    {
        SectionScene scene = await this.StartAsync(arrange: static s => s.Time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"))).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            Dates(scene, 4);
            DateTime date = DateTime.Parse(day, CultureInfo.InvariantCulture);
            Inbox(scene).Dates.FromDate = date;
            Inbox(scene).Dates.ToDate = date;

            Assert.Equal((Unix(from), Unix(to)), (this.Asked.FromUnixMs, this.Asked.ToUnixMs));
        }
    }

    [SingleThreadTheory]
    [InlineData(0, "2026-03-29T01:00Z")]
    [InlineData(1, "2026-10-24T22:00Z")]
    public void AMidnightTheClocksSkipOrRepeat_StillBeginsTheDay(int which, string expected)
    {
        // Clocks that go forward at midnight on 29 March and back at 01:00 on 25 October, so that midnight comes twice.
        TimeZoneInfo.AdjustmentRule rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2026, 1, 1),
            new DateTime(2026, 12, 31),
            TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 3, 29),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 1, 0, 0), 10, 25));
        TimeZoneInfo zone = TimeZoneInfo.CreateCustomTimeZone("nx-test", TimeSpan.FromHours(1), "nx", "nx", "nx", [rule]);

        DateTimeOffset start = LocalDays.Start(new DateTime(2026, which == 0 ? 3 : 10, which == 0 ? 29 : 25), zone);

        // 29 March: 00:00 to 01:00 does not exist, so the day begins at 01:00 local, which is 00:00 UTC.
        Assert.Equal(Unix(which == 0 ? "2026-03-28T23:00Z" : expected), start.ToUnixTimeMilliseconds());
    }
}
