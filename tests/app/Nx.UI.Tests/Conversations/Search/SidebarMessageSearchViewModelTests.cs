// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Conversations.Search;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class SidebarMessageSearchViewModelTests
{
    private static readonly Guid s_roomA = Guid.Parse("01930000-0000-7000-8000-00000000e4a1");
    private static readonly Guid s_roomB = Guid.Parse("01930000-0000-7000-8000-00000000e4a2");
    private static readonly Guid s_roomOmni = Guid.Parse("01930000-0000-7000-8000-00000000e4a3");
    private static readonly Guid s_roomMissing = Guid.Parse("01930000-0000-7000-8000-00000000e4a4");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = TestSessions.Substitute();

        public FakeTimeProvider Time { get; } = new(s_now);

        public FakeActiveRoomContext Context { get; } = new();

        public List<Guid> Selected { get; } = [];

        public bool HighlightResult { get; set; } = true;

        public WorkspaceSection Section { get; set; } = WorkspaceSection.InternalChat;

        public bool RoomOpens { get; set; } = true;

        public SidebarMessageSearchViewModel Vm { get; }

        public Harness()
        {
            Dictionary<Guid, ConversationRoomItem> rooms = new()
            {
                [s_roomA] = Room(s_roomA, "Team A", WorkspaceSection.InternalChat),
                [s_roomB] = Room(s_roomB, "Team B", WorkspaceSection.InternalChat),
                [s_roomOmni] = Room(s_roomOmni, "Khách hàng", WorkspaceSection.Omnichannel),
            };
            MessageJumpCoordinator jump = new(
                this.Context,
                id =>
                {
                    this.Selected.Add(id);
                    this.Context.ActiveRoomId = this.RoomOpens ? id : this.Context.ActiveRoomId;
                    return Task.CompletedTask;
                },
                _ => this.HighlightResult,
                (_, _, _) => Task.FromResult((OpStatus.Ok, true)));
            this.Vm = new SidebarMessageSearchViewModel(
                this.Session,
                new LocalizationService(),
                this.Time,
                jump,
                id => rooms.GetValueOrDefault(id),
                () => this.Section);
        }

        public void Returns(string query, params ChatMessageItem[] hits)
            => _ = this.Session.Search.SearchRoomMessagesAsync(Guid.Empty, query, null, null, null, SidebarMessageSearchViewModel.PageSize, null, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new MessageSearchPage(OpStatus.Ok, hits)));
    }

    private static ConversationRoomItem Room(Guid id, string title, WorkspaceSection section)
        => new() { RoomId = id, Section = section, Kind = ConversationKind.PublicChannel, Title = title };

    private static ChatMessageItem Hit(string body, Guid roomId, long roomSeq = 1)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = roomId,
            RoomSeq = roomSeq,
            SenderId = Guid.CreateVersion7(),
            SenderName = "An",
            Body = body,
            CreatedAtUtc = s_now.AddSeconds(-5),
        };

    private static async Task Count(Harness h, int expected)
        => _ = await h.Session.Search.Received(expected).SearchRoomMessagesAsync(Guid.Empty, Arg.Any<string>(), null, null, null, Arg.Any<int>(), null, Arg.Any<CancellationToken>()).ConfigureAwait(true);

    [Fact]
    public async Task SetQuery_BelowTwoChars_NeverCallsSession_AndStaysInactive()
    {
        Harness h = new();

        h.Vm.SetQuery(" a ");
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await h.Vm.Settled.ConfigureAwait(true);

        await Count(h, 0).ConfigureAwait(true);
        Assert.False(h.Vm.IsActive);
        Assert.False(h.Vm.IsSearching);
    }

    [Fact]
    public async Task SetQuery_AfterDebounce_CallsSessionOnceWithGuidEmptyAndTrimmedQuery()
    {
        Harness h = new();
        h.Returns("báo cáo");

        h.Vm.SetQuery("  báo cáo ");
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce - TimeSpan.FromMilliseconds(1));
        await Count(h, 0).ConfigureAwait(true);
        Assert.True(h.Vm.IsActive);

        h.Time.Advance(TimeSpan.FromMilliseconds(1));
        await h.Vm.Settled.ConfigureAwait(true);

        _ = await h.Session.Search.Received(1).SearchRoomMessagesAsync(Guid.Empty, "báo cáo", null, null, null, SidebarMessageSearchViewModel.PageSize, null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task SetQuery_BurstOfKeystrokes_CoalescesIntoOneCallForTheLastQuery()
    {
        Harness h = new();
        h.Returns("báo cáo");

        h.Vm.SetQuery("bá");
        h.Time.Advance(TimeSpan.FromMilliseconds(100));
        h.Vm.SetQuery("báo");
        h.Time.Advance(TimeSpan.FromMilliseconds(100));
        h.Vm.SetQuery("báo cáo");
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await h.Vm.Settled.ConfigureAwait(true);

        await Count(h, 1).ConfigureAwait(true);
        _ = await h.Session.Search.Received(1).SearchRoomMessagesAsync(Guid.Empty, "báo cáo", null, null, null, Arg.Any<int>(), null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task SetQuery_NewQueryWhileSearchInFlight_CancelsStaleCall_AndDiscardsItsResults()
    {
        Harness h = new();
        TaskCompletionSource<MessageSearchPage> first = new();
        CancellationToken firstToken = default;
        _ = h.Session.Search.SearchRoomMessagesAsync(Guid.Empty, "báo cáo", null, null, null, Arg.Any<int>(), null, Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                firstToken = call.Arg<CancellationToken>();
                return first.Task;
            });
        h.Returns("kế hoạch", Hit("kế hoạch mới", s_roomB));

        h.Vm.SetQuery("báo cáo");
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await Task.Yield();
        Task firstRun = h.Vm.Settled;

        h.Vm.SetQuery("kế hoạch");
        Assert.True(firstToken.IsCancellationRequested);
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await h.Vm.Settled.ConfigureAwait(true);

        first.SetResult(new MessageSearchPage(OpStatus.Ok, [Hit("báo cáo cũ", s_roomA)]));
        await firstRun.ConfigureAwait(true);

        SidebarMessageHitViewModel row = Assert.Single(h.Vm.Results);
        Assert.Equal(s_roomB, row.RoomId);
    }

    [Fact]
    public async Task SetQuery_ClearedToEmpty_ClearsResultsCancelsInFlight_AndDeactivates()
    {
        Harness h = new();
        h.Returns("báo cáo", Hit("báo cáo", s_roomA));
        h.Vm.SetQuery("báo cáo");
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await h.Vm.Settled.ConfigureAwait(true);
        _ = Assert.Single(h.Vm.Results);

        h.Vm.SetQuery(string.Empty);

        Assert.Empty(h.Vm.Results);
        Assert.False(h.Vm.IsActive);
        Assert.False(h.Vm.IsSearching);
        Assert.False(h.Vm.HasNoResults);
        Assert.Equal(string.Empty, h.Vm.Notice);
    }

    [Fact]
    public async Task SetQuery_UnaccentedQuery_ProjectsAccentedSnippetWithMatch()
    {
        Harness h = new();
        h.Returns("dang quoc viet", Hit("Đặng Quốc Việt đã gửi báo cáo tuần", s_roomA));

        h.Vm.SetQuery("dang quoc viet");
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await h.Vm.Settled.ConfigureAwait(true);

        SidebarMessageHitViewModel row = Assert.Single(h.Vm.Results);
        Assert.Equal("Đặng Quốc Việt", row.SnippetMatch);
        Assert.Equal("Team A", row.RoomTitle);
        Assert.Equal("An", row.SenderName);
        Assert.False(string.IsNullOrEmpty(row.TimestampText));
    }

    [Fact]
    public async Task Results_DropHitsForRoomsMissingFromCache()
    {
        Harness h = new();
        h.Returns("báo cáo", Hit("báo cáo 1", s_roomMissing), Hit("báo cáo 2", s_roomA));

        h.Vm.SetQuery("báo cáo");
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await h.Vm.Settled.ConfigureAwait(true);

        SidebarMessageHitViewModel row = Assert.Single(h.Vm.Results);
        Assert.Equal(s_roomA, row.RoomId);
    }

    [Fact]
    public async Task Results_DropHitsFromOtherSection()
    {
        Harness h = new();
        h.Returns("báo cáo", Hit("báo cáo khách", s_roomOmni));

        h.Vm.SetQuery("báo cáo");
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await h.Vm.Settled.ConfigureAwait(true);

        Assert.Empty(h.Vm.Results);
        Assert.True(h.Vm.HasNoResults);
    }

    [Fact]
    public async Task CustomerSection_SendsNoSearch_AndSaysSoInsteadOfNothingFound()
    {
        Harness h = new();
        h.Returns("báo cáo", Hit("báo cáo", s_roomA));
        h.Vm.SetQuery("báo cáo");
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await h.Vm.Settled.ConfigureAwait(true);
        _ = Assert.Single(h.Vm.Results);

        h.Section = WorkspaceSection.Omnichannel;
        h.Vm.SetQuery("báo cáo");
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await h.Vm.Settled.ConfigureAwait(true);

        await Count(h, 1).ConfigureAwait(true);
        Assert.True(h.Vm.IsActive);
        Assert.True(h.Vm.IsNotSearched);
        Assert.False(h.Vm.IsSearching);
        Assert.False(h.Vm.HasNoResults);
        Assert.Empty(h.Vm.Results);
    }

    [Fact]
    public async Task CustomerSection_ShortQueryOrReset_ShowsNoLine()
    {
        Harness h = new() { Section = WorkspaceSection.Omnichannel };

        h.Vm.SetQuery("báo cáo");
        Assert.True(h.Vm.IsNotSearched);
        h.Vm.SetQuery("b");
        Assert.False(h.Vm.IsNotSearched);

        h.Vm.SetQuery("báo cáo");
        h.Vm.Reset();
        Assert.False(h.Vm.IsNotSearched);

        await h.Vm.Settled.ConfigureAwait(true);
    }

    [Fact]
    public async Task CustomerSection_EnteredWhileASearchRuns_CancelsItAndStopsSearching()
    {
        Harness h = new();
        TaskCompletionSource<MessageSearchPage> answer = new();
        CancellationToken token = default;
        _ = h.Session.Search.SearchRoomMessagesAsync(Guid.Empty, "báo cáo", null, null, null, Arg.Any<int>(), null, Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                token = call.Arg<CancellationToken>();
                return answer.Task;
            });
        h.Vm.SetQuery("báo cáo");
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await Task.Yield();
        Task run = h.Vm.Settled;

        h.Section = WorkspaceSection.Omnichannel;
        h.Vm.SetQuery("báo cáo");
        Assert.True(token.IsCancellationRequested);
        answer.SetResult(new MessageSearchPage(OpStatus.Ok, [Hit("báo cáo", s_roomA)]));
        await run.ConfigureAwait(true);

        Assert.False(h.Vm.IsSearching);
        Assert.Empty(h.Vm.Results);
    }

    [Fact]
    public async Task Results_NoHits_SetsHasNoResults()
    {
        Harness h = new();
        h.Returns("không có");

        h.Vm.SetQuery("không có");
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await h.Vm.Settled.ConfigureAwait(true);

        Assert.True(h.Vm.HasNoResults);
        Assert.False(h.Vm.IsSearching);
        Assert.Empty(h.Vm.Results);
    }

    [Fact]
    public async Task Jump_ToARoomThatCouldNotBeOpened_SaysTheJumpFailed()
    {
        Harness h = new() { RoomOpens = false, HighlightResult = false };
        h.Returns("báo cáo", Hit("báo cáo", s_roomB, roomSeq: 7));
        h.Vm.SetQuery("báo cáo");
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await h.Vm.Settled.ConfigureAwait(true);

        h.Vm.Results[0].JumpCommand.Execute(null);
        await Task.Yield();

        Assert.Equal(new LocalizationService().ActionFailedNotice, h.Vm.Notice);
    }

    [Fact]
    public async Task Jump_OnHit_SelectsRoomAndShowsNoNotice()
    {
        Harness h = new();
        h.Returns("báo cáo", Hit("báo cáo", s_roomB, roomSeq: 7));
        h.Vm.SetQuery("báo cáo");
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await h.Vm.Settled.ConfigureAwait(true);

        h.Vm.Results[0].JumpCommand.Execute(null);
        await Task.Yield();

        Assert.Equal([s_roomB], h.Selected);
        Assert.Equal(string.Empty, h.Vm.Notice);
    }

    [Fact]
    public async Task Jump_WhenMessageGone_ShowsSearchMessageUnavailableNotice_AndKeepsResults()
    {
        Harness h = new() { HighlightResult = false };
        h.Returns("báo cáo", Hit("báo cáo", s_roomA));
        h.Vm.SetQuery("báo cáo");
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await h.Vm.Settled.ConfigureAwait(true);

        h.Vm.Results[0].JumpCommand.Execute(null);
        await Task.Yield();

        Assert.Equal(new LocalizationService().Get("SearchMessageUnavailable"), h.Vm.Notice);
        _ = Assert.Single(h.Vm.Results);
    }

    [Fact]
    public async Task SetQuery_Over200Chars_IsCappedAt200()
    {
        Harness h = new();
        string capped = new('x', RoomMessageSearchViewModel.MaxQueryLength);
        h.Returns(capped);

        h.Vm.SetQuery(new string('x', 300));
        h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await h.Vm.Settled.ConfigureAwait(true);

        _ = await h.Session.Search.Received(1).SearchRoomMessagesAsync(Guid.Empty, capped, null, null, null, Arg.Any<int>(), null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }
}
