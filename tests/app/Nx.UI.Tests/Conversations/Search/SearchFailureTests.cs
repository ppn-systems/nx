// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Messages;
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

/// <summary>A search that was refused, failed or got no answer says so, and never "nothing found".</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class SearchFailureTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    public static TheoryData<string> Failures => ["forbidden", "rateLimited", "fault", "rejection", "timeout"];

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Sidebar_ThroughTheRealSession_ShowsTheFailure(string failure)
    {
        SessionHarness h = new([]);
        await using ConfiguredAsyncDisposable scope = h.ConfigureAwait(true);
        Fails(h, failure);
        FakeTimeProvider time = new(s_now);
        SidebarMessageSearchViewModel vm = Sidebar(h.Session, time);

        await SearchAsync(vm, time, "xin").ConfigureAwait(true);

        Assert.True(vm.HasFailed);
        Assert.False(vm.HasNoResults);
        Assert.False(vm.IsSearching);
        Assert.Empty(vm.Results);
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Room_ThroughTheRealSession_ShowsTheFailure(string failure)
    {
        SessionHarness h = new([]);
        await using ConfiguredAsyncDisposable scope = h.ConfigureAwait(true);
        Fails(h, failure);
        RoomMessageSearchViewModel vm = Room(h.Session);
        vm.Query = "xin";

        await vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.HasFailed);
        Assert.False(vm.HasNoResults);
        Assert.False(vm.ShowHint);
        Assert.False(vm.IsSearching);
        Assert.False(vm.CanLoadMore);
    }

    [Fact]
    public async Task OkWithNoHit_StillSaysNothingFound()
    {
        SessionHarness h = new([]);
        await using ConfiguredAsyncDisposable scope = h.ConfigureAwait(true);
        _ = h.Socket.Messages.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default, default)
            .ReturnsForAnyArgs((OpStatus.Ok, (IReadOnlyList<ChatMessageSnapshot>)[]));
        FakeTimeProvider time = new(s_now);
        SidebarMessageSearchViewModel sidebar = Sidebar(h.Session, time);
        RoomMessageSearchViewModel room = Room(h.Session);
        room.Query = "xin";

        await SearchAsync(sidebar, time, "xin").ConfigureAwait(true);
        await room.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(sidebar.HasNoResults);
        Assert.False(sidebar.HasFailed);
        Assert.True(room.HasNoResults);
        Assert.False(room.HasFailed);
    }

    [Fact]
    public async Task CallersOwnCancellation_StillThrows()
    {
        SessionHarness h = new([]);
        await using ConfiguredAsyncDisposable scope = h.ConfigureAwait(true);
        using CancellationTokenSource cts = new();
        await cts.CancelAsync().ConfigureAwait(true);
        _ = h.Socket.Messages.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default, default)
            .ThrowsAsyncForAnyArgs(new OperationCanceledException());

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => h.Session.Search.SearchRoomMessagesAsync(SessionHarness.Room, "xin", ct: cts.Token)).ConfigureAwait(true);
    }

    [Fact]
    public async Task Sidebar_FailureAfterSuccess_ShowsNoOldHit_AndIsNotRepeatedByItself()
    {
        Double d = new();
        d.Answers("an", Ok(Hit("an 1")));
        d.Answers("anh", Failed());
        FakeTimeProvider time = new(s_now);
        SidebarMessageSearchViewModel vm = Sidebar(d.Session, time);
        await SearchAsync(vm, time, "an").ConfigureAwait(true);
        _ = Assert.Single(vm.Results);

        await SearchAsync(vm, time, "anh").ConfigureAwait(true);
        time.Advance(TimeSpan.FromMinutes(5));
        await vm.Settled.ConfigureAwait(true);

        Assert.Empty(vm.Results);
        Assert.True(vm.HasFailed);
        Assert.Equal(2, d.Calls);
    }

    [Fact]
    public async Task Sidebar_Retry_RunsTheSameQueryAtOnce_AndTheLineLeaves()
    {
        Double d = new();
        TaskCompletionSource<MessageSearchPage> second = new();
        d.Answers("an", Failed(), second.Task);
        FakeTimeProvider time = new(s_now);
        SidebarMessageSearchViewModel vm = Sidebar(d.Session, time);
        await SearchAsync(vm, time, "an").ConfigureAwait(true);

        vm.RetryCommand.Execute(null);

        // No time passes: the button does not wait as typing does.
        Assert.Equal(2, d.Calls);
        Assert.False(vm.HasFailed);
        Assert.True(vm.IsSearching);
        second.SetResult(new MessageSearchPage(OpStatus.Ok, [Hit("an 2")]));
        await vm.Settled.ConfigureAwait(true);
        _ = Assert.Single(vm.Results);
        Assert.False(vm.IsSearching);
    }

    [Theory]
    [InlineData("anh", WorkspaceSection.InternalChat)]
    [InlineData("a", WorkspaceSection.InternalChat)]
    [InlineData("an", WorkspaceSection.Omnichannel)]
    [InlineData("an", WorkspaceSection.PersonalMe)]
    public async Task Sidebar_TheLineLeaves_WithTheQueryOrTheSectionItWasAbout(string next, WorkspaceSection section)
    {
        Double d = new();
        d.Answers("an", Failed());
        d.Answers("anh", Ok());
        FakeTimeProvider time = new(s_now);
        WorkspaceSection shown = WorkspaceSection.InternalChat;
        SidebarMessageSearchViewModel vm = Sidebar(d.Session, time, () => shown);
        await SearchAsync(vm, time, "an").ConfigureAwait(true);
        Assert.True(vm.HasFailed);

        shown = section;
        vm.SetQuery(next);

        Assert.False(vm.HasFailed);
    }

    [Fact]
    public async Task Sidebar_TheMeTab_SendsNothing_AlsoNotAPendingSearch_AndTheSectionShownThenAsks()
    {
        Double d = new();
        d.Answers("an", Ok(Hit("an 1")));
        FakeTimeProvider time = new(s_now);
        WorkspaceSection shown = WorkspaceSection.InternalChat;
        SidebarMessageSearchViewModel vm = Sidebar(d.Session, time, () => shown);

        vm.SetQuery("an");
        shown = WorkspaceSection.PersonalMe;
        vm.SetQuery("an");
        time.Advance(SidebarMessageSearchViewModel.Debounce);
        await vm.Settled.ConfigureAwait(true);

        Assert.Equal(0, d.Calls);
        Assert.False(vm.IsSearching);
        Assert.False(vm.HasNoResults);

        shown = WorkspaceSection.InternalChat;
        await SearchAsync(vm, time, "an").ConfigureAwait(true);
        Assert.Equal(1, d.Calls);
        _ = Assert.Single(vm.Results);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Sidebar_AReplacedSearch_NeverShowsItsFailure(bool olderAnswersFirst)
    {
        Double d = new();
        TaskCompletionSource<MessageSearchPage> older = new();
        TaskCompletionSource<MessageSearchPage> newer = new();
        d.Answers("an", older.Task);
        d.Answers("anh", newer.Task);
        FakeTimeProvider time = new(s_now);
        SidebarMessageSearchViewModel vm = Sidebar(d.Session, time);
        vm.SetQuery("an");
        time.Advance(SidebarMessageSearchViewModel.Debounce);
        await Task.Yield();
        Task first = vm.Settled;
        vm.SetQuery("anh");
        time.Advance(SidebarMessageSearchViewModel.Debounce);
        await Task.Yield();

        if (olderAnswersFirst)
        {
            older.SetResult(new MessageSearchPage(OpStatus.Fault, []));
            await first.ConfigureAwait(true);
            Assert.False(vm.HasFailed);
            Assert.True(vm.IsSearching);
        }

        newer.SetResult(new MessageSearchPage(OpStatus.Ok, [Hit("anh")]));
        await vm.Settled.ConfigureAwait(true);
        if (!olderAnswersFirst)
        {
            older.SetResult(new MessageSearchPage(OpStatus.Fault, []));
            await first.ConfigureAwait(true);
        }

        Assert.False(vm.HasFailed);
        _ = Assert.Single(vm.Results);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Room_AReplacedSearch_NeverShowsItsFailure(bool olderAnswersFirst)
    {
        Double d = new();
        TaskCompletionSource<MessageSearchPage> older = new();
        TaskCompletionSource<MessageSearchPage> newer = new();
        d.Answers("an", older.Task);
        d.Answers("anh", newer.Task);
        RoomMessageSearchViewModel vm = Room(d.Session);
        vm.Query = "an";
        Task first = vm.ExecuteCommand.ExecuteAsync(null);
        vm.Query = "anh";
        Task second = vm.ExecuteCommand.ExecuteAsync(null);

        if (olderAnswersFirst)
        {
            older.SetResult(new MessageSearchPage(OpStatus.Fault, []));
            await first.ConfigureAwait(true);
            Assert.False(vm.HasFailed);
            Assert.True(vm.IsSearching);
        }

        newer.SetResult(new MessageSearchPage(OpStatus.Ok, [Hit("anh")]));
        await second.ConfigureAwait(true);
        if (!olderAnswersFirst)
        {
            older.SetResult(new MessageSearchPage(OpStatus.Fault, []));
            await first.ConfigureAwait(true);
        }

        Assert.False(vm.HasFailed);
        _ = Assert.Single(vm.Results);
    }

    [Fact]
    public async Task Room_AFailedNewSearch_ShowsNoOldHit_NoLoadMore_AndNoNothingFound()
    {
        Double d = new();
        d.Answers("an", Ok(Page()));
        d.Answers("anh", Failed());
        d.Answers("xy", Ok());
        RoomMessageSearchViewModel vm = Room(d.Session);
        vm.Query = "an";
        await vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.True(vm.CanLoadMore);

        vm.Query = "anh";
        await vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Empty(vm.Results);
        Assert.False(vm.CanLoadMore);
        Assert.True(vm.HasFailed);

        // Also after a search that found nothing.
        vm.Query = "xy";
        await vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.False(vm.HasFailed);
        Assert.True(vm.HasNoResults);
        vm.Query = "anh";
        await vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.False(vm.HasNoResults);
    }

    [Fact]
    public async Task Room_AFailedNextPage_KeepsTheHits_AndTheNextTryLoadsIt()
    {
        Double d = new();
        TaskCompletionSource<MessageSearchPage> retry = new();
        d.Answers("an", Ok(Page()), Failed(), retry.Task);
        RoomMessageSearchViewModel vm = Room(d.Session);
        vm.Query = "an";
        await vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        await vm.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(RoomMessageSearchViewModel.PageSize, vm.Results.Count);
        Assert.True(vm.HasFailed);
        Assert.True(vm.CanLoadMore);
        Assert.False(vm.HasNoResults);

        Task next = vm.LoadMoreCommand.ExecuteAsync(null);
        Assert.False(vm.HasFailed);
        retry.SetResult(new MessageSearchPage(OpStatus.Ok, [Hit("tail")]));
        await next.ConfigureAwait(true);
        Assert.Equal(RoomMessageSearchViewModel.PageSize + 1, vm.Results.Count);
        Assert.False(vm.HasFailed);
    }

    [Fact]
    public async Task Room_EmptyingTheSearch_TakesTheLineAway_AndTheHintFollows()
    {
        Double d = new();
        d.Answers("an", Failed());
        RoomMessageSearchViewModel vm = Room(d.Session);
        vm.Query = "an";
        await vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
        List<string?> changed = [];
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.Query = string.Empty;
        changed.Clear();
        await vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(vm.HasFailed);
        Assert.True(vm.ShowHint);
        Assert.Contains(nameof(vm.ShowHint), changed);
    }

    private static Task<MessageSearchPage> Ok(params ChatMessageItem[] hits) => Task.FromResult(new MessageSearchPage(OpStatus.Ok, hits));

    private static Task<MessageSearchPage> Failed() => Task.FromResult(new MessageSearchPage(OpStatus.Fault, []));

    private static ChatMessageItem[] Page() => [.. Enumerable.Range(0, RoomMessageSearchViewModel.PageSize).Select(i => Hit($"an {i}"))];

    private static ChatMessageItem Hit(string body)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = SessionHarness.Room,
            RoomSeq = 1,
            SenderId = SessionHarness.Other,
            SenderName = "An",
            Body = body,
            CreatedAtUtc = s_now.AddSeconds(-5),
        };

    private static void Fails(SessionHarness h, string failure)
    {
        Exception? thrown = failure switch
        {
            "rejection" => new RequestRejectedException(ProtocolReason.FORBIDDEN, ProtocolAdvice.NONE, 0x2010, 7, TimeSpan.Zero, 0),
            "timeout" => new TimeoutException(),
            _ => null,
        };
        OpStatus status = failure switch
        {
            "forbidden" => OpStatus.Forbidden,
            "rateLimited" => OpStatus.RateLimited,
            _ => OpStatus.Fault,
        };
        _ = h.Socket.Messages.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default, default)
            .ReturnsForAnyArgs(_ => thrown is null
                ? Task.FromResult((status, (IReadOnlyList<ChatMessageSnapshot>)[]))
                : Task.FromException<(OpStatus, IReadOnlyList<ChatMessageSnapshot>)>(thrown));
    }

    private static Task SearchAsync(SidebarMessageSearchViewModel vm, FakeTimeProvider time, string query)
    {
        vm.SetQuery(query);
        time.Advance(SidebarMessageSearchViewModel.Debounce);
        return vm.Settled;
    }

    private static ConversationRoomItem RoomItem()
        => new() { RoomId = SessionHarness.Room, Section = WorkspaceSection.InternalChat, Kind = ConversationKind.PublicChannel, Title = "Team" };

    private static MessageJumpCoordinator Jump(FakeActiveRoomContext context)
        => new(context, _ => Task.CompletedTask, _ => true, (_, _, _) => Task.FromResult((OpStatus.Ok, true)));

    private static SidebarMessageSearchViewModel Sidebar(IWorkspaceSession session, FakeTimeProvider time, Func<WorkspaceSection>? section = null)
        => new(
            session,
            new LocalizationService(),
            time,
            Jump(new FakeActiveRoomContext()),
            static _ => RoomItem(),
            section ?? (static () => WorkspaceSection.InternalChat));

    private static RoomMessageSearchViewModel Room(IWorkspaceSession session)
    {
        FakeActiveRoomContext context = new() { ActiveRoomId = SessionHarness.Room, ActiveRoom = RoomItem() };
        return new RoomMessageSearchViewModel(session, new LocalizationService(), new FakeTimeProvider(s_now), context, Jump(context), () => []);
    }

    // A session that answers each query in turn, the last answer again after that, and counts the calls.
    private sealed class Double
    {
        private readonly Dictionary<string, Queue<Task<MessageSearchPage>>> _answers = [];

        public Double()
        {
            this.Session = TestSessions.Substitute();
            _ = this.Session.Search.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
                .ReturnsForAnyArgs(call =>
                {
                    this.Calls++;
                    Queue<Task<MessageSearchPage>> queue = _answers[call.ArgAt<string>(1)];
                    return queue.Count > 1 ? queue.Dequeue() : queue.Peek();
                });
        }

        public IWorkspaceSession Session { get; }

        public int Calls { get; private set; }

        public void Answers(string query, params Task<MessageSearchPage>[] pages) => _answers[query] = new(pages);
    }
}
