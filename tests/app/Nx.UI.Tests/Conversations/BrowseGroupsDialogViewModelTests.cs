// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Xunit;

namespace Nx.UI.Tests.Conversations;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class BrowseGroupsDialogViewModelTests
{
    private static readonly Guid s_news = Guid.Parse("01930000-0000-7000-8000-00000000e001");
    private static readonly Guid s_club = Guid.Parse("01930000-0000-7000-8000-00000000e002");

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = TestSessions.Substitute();

        public LocalizationService Loc { get; } = new();

        public FakeTimeProvider Time { get; } = new();

        public List<string> Events { get; } = [];

        public BrowseGroupsDialogViewModel Vm { get; }

        public Harness()
        {
            this.Answers(string.Empty, Page(Row(s_news, "news"), Row(s_club, "club", joined: true)));
            _ = this.Session.RoomDirectory.JoinPublicChannelAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
            this.Vm = new BrowseGroupsDialogViewModel(
                this.Session.RoomDirectory,
                this.Loc,
                _ =>
                {
                    this.Events.Add("reload");
                    return Task.CompletedTask;
                },
                id =>
                {
                    this.Events.Add($"{(this.Vm!.IsOpen ? "open-while-still-open" : "open")} {id}");
                    return Task.CompletedTask;
                },
                this.Time);
        }

        public void Answers(string query, PublicChannelPage page)
            => _ = this.Session.RoomDirectory.ListPublicChannelsAsync(query, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(page);

        public Task OpenAsync() => this.Vm.OpenCommand.ExecuteAsync(null);

        public Task TypingPausesAsync()
        {
            this.Time.Advance(MemberSearch.Debounce);
            return this.Vm.Settled;
        }

        public Task SelectAsync(Guid roomId) => this.Vm.SelectCommand.ExecuteAsync(this.Vm.Groups.Single(g => g.RoomId == roomId));
    }

    private static PublicChannelItem Row(Guid id, string name, bool joined = false) => new(id, name, string.Empty, 3, joined);

    private static PublicChannelPage Page(params PublicChannelItem[] rows) => new(OpStatus.Ok, rows, false);

    private static IEnumerable<string> Asked(IWorkspaceSession session)
        => session.RoomDirectory.ReceivedCalls()
            .Where(static c => c.GetMethodInfo().Name == nameof(IRoomDirectoryWorkspaceSession.ListPublicChannelsAsync))
            .Select(static c => (string)c.GetArguments()[0]!);

    [Fact]
    public async Task Typing_SendsOneRequestPerPause()
    {
        Harness h = new();
        h.Answers("new", Page(Row(s_news, "news")));
        await h.OpenAsync().ConfigureAwait(true);

        h.Vm.SearchQuery = "n";
        h.Time.Advance(MemberSearch.Debounce / 2);
        h.Vm.SearchQuery = "ne";
        h.Time.Advance(MemberSearch.Debounce / 2);
        h.Vm.SearchQuery = "new";
        await h.TypingPausesAsync().ConfigureAwait(true);

        Assert.Equal([string.Empty, "new"], Asked(h.Session));
        Assert.Equal(s_news, Assert.Single(h.Vm.Groups).RoomId);
    }

    [Fact]
    public async Task LateAnswerToAnOlderText_IsNotApplied()
    {
        Harness h = new();
        TaskCompletionSource<PublicChannelPage> slow = new();
        _ = h.Session.RoomDirectory.ListPublicChannelsAsync("old", Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(slow.Task);
        h.Answers("new", Page(Row(s_news, "news")));
        await h.OpenAsync().ConfigureAwait(true);
        h.Vm.SearchQuery = "old";
        h.Time.Advance(MemberSearch.Debounce);
        Task older = h.Vm.Settled;

        h.Vm.SearchQuery = "new";
        await h.TypingPausesAsync().ConfigureAwait(true);
        slow.SetResult(Page(Row(s_club, "old club")));
        await older.ConfigureAwait(true);

        Assert.Equal(s_news, Assert.Single(h.Vm.Groups).RoomId);
        Assert.False(h.Vm.IsLoading);
    }

    [Fact]
    public async Task LoadMore_AsksAfterTheLastRow_UntilTheServerSaysThereIsNoMore()
    {
        Harness h = new();
        _ = h.Session.RoomDirectory.ListPublicChannelsAsync(string.Empty, Guid.Empty, Arg.Any<CancellationToken>())
            .Returns(new PublicChannelPage(OpStatus.Ok, [Row(s_news, "news")], true));
        _ = h.Session.RoomDirectory.ListPublicChannelsAsync(string.Empty, s_news, Arg.Any<CancellationToken>())
            .Returns(Page(Row(s_club, "club")));
        await h.OpenAsync().ConfigureAwait(true);

        await h.Vm.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);
        await h.Vm.LoadMoreCommand.ExecuteAsync(null);

        Assert.Equal([s_news, s_club], h.Vm.Groups.Select(static g => g.RoomId));
        Assert.Equal(2, Asked(h.Session).Count());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EmptyAndFailed_AreToldApart(bool answered)
    {
        Harness h = new();
        h.Answers(string.Empty, new PublicChannelPage(answered ? OpStatus.Ok : OpStatus.Forbidden, [], false));

        await h.OpenAsync().ConfigureAwait(true);

        Assert.Equal(answered, h.Vm.HasNoGroups);
        Assert.Equal(!answered, h.Vm.HasFailed);
        Assert.False(h.Vm.IsLoading);
    }

    [Fact]
    public async Task Join_SendsTheIdOnce_ReloadsClosesAndOpensTheGroup()
    {
        Harness h = new();
        await h.OpenAsync().ConfigureAwait(true);

        await h.SelectAsync(s_news).ConfigureAwait(true);

        _ = await h.Session.RoomDirectory.Received(1).JoinPublicChannelAsync(s_news, Arg.Any<CancellationToken>());
        Assert.Equal(["reload", $"open {s_news}"], h.Events);
        Assert.False(h.Vm.IsOpen);
    }

    [Fact]
    public async Task JoinedRow_OpensTheGroupAndSendsNoJoin()
    {
        Harness h = new();
        await h.OpenAsync().ConfigureAwait(true);

        await h.SelectAsync(s_club).ConfigureAwait(true);

        _ = await h.Session.RoomDirectory.DidNotReceive().JoinPublicChannelAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        Assert.Equal([$"open {s_club}"], h.Events);
        Assert.False(h.Vm.IsOpen);
    }

    [Fact]
    public async Task RefusedJoin_KeepsTheDialogOpen_SaysSoAndListsAgain()
    {
        Harness h = new();
        _ = h.Session.RoomDirectory.JoinPublicChannelAsync(s_news, Arg.Any<CancellationToken>()).Returns(OpStatus.Forbidden);
        await h.OpenAsync().ConfigureAwait(true);

        await h.SelectAsync(s_news).ConfigureAwait(true);
        await h.Vm.Settled.ConfigureAwait(true);

        Assert.True(h.Vm.IsOpen);
        Assert.Equal(h.Loc.BrowseGroupsJoinRefused, h.Vm.Notice.Text);
        Assert.Equal([string.Empty, string.Empty], Asked(h.Session));
        Assert.Empty(h.Events);
    }

    [Fact]
    public async Task JoinWithoutAnswer_SaysThatItIsNotKnown()
    {
        Harness h = new();
        _ = h.Session.RoomDirectory.JoinPublicChannelAsync(s_news, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<OpStatus>(new TimeoutException()));
        await h.OpenAsync().ConfigureAwait(true);

        await h.SelectAsync(s_news).ConfigureAwait(true);

        Assert.True(h.Vm.IsOpen);
        Assert.Equal(h.Loc.ActionUnconfirmedNotice, h.Vm.Notice.Text);
        Assert.Empty(h.Events);
    }

    [Fact]
    public async Task ClosedWhileJoining_ReloadsButTakesTheMemberNowhere()
    {
        Harness h = new();
        TaskCompletionSource<OpStatus> join = new();
        _ = h.Session.RoomDirectory.JoinPublicChannelAsync(s_news, Arg.Any<CancellationToken>()).Returns(join.Task);
        await h.OpenAsync().ConfigureAwait(true);
        Task joining = h.SelectAsync(s_news);

        h.Vm.CloseCommand.Execute(null);
        join.SetResult(OpStatus.Ok);
        await joining.ConfigureAwait(true);

        Assert.Equal(["reload"], h.Events);
    }

    [Fact]
    public async Task TypingWhileJoining_StillReloadsClosesAndOpensTheGroup()
    {
        Harness h = new();
        TaskCompletionSource<OpStatus> join = new();
        _ = h.Session.RoomDirectory.JoinPublicChannelAsync(s_news, Arg.Any<CancellationToken>()).Returns(join.Task);
        h.Answers("new", Page(Row(s_news, "news")));
        await h.OpenAsync().ConfigureAwait(true);
        Task joining = h.SelectAsync(s_news);

        h.Vm.SearchQuery = "new";
        await h.TypingPausesAsync().ConfigureAwait(true);
        join.SetResult(OpStatus.Ok);
        await joining.ConfigureAwait(true);

        Assert.Equal(["reload", $"open {s_news}"], h.Events);
        Assert.False(h.Vm.IsOpen);
    }

    [Fact]
    public async Task TypingWhileAJoinIsRefused_SaysSoInTheDialogAndListsTheTypedTextAgain()
    {
        Harness h = new();
        TaskCompletionSource<OpStatus> join = new();
        _ = h.Session.RoomDirectory.JoinPublicChannelAsync(s_news, Arg.Any<CancellationToken>()).Returns(join.Task);
        h.Answers("new", Page(Row(s_news, "news")));
        await h.OpenAsync().ConfigureAwait(true);
        Task joining = h.SelectAsync(s_news);

        h.Vm.SearchQuery = "new";
        await h.TypingPausesAsync().ConfigureAwait(true);
        join.SetResult(OpStatus.Forbidden);
        await joining.ConfigureAwait(true);
        await h.Vm.Settled.ConfigureAwait(true);

        Assert.True(h.Vm.IsOpen);
        Assert.Equal(h.Loc.BrowseGroupsJoinRefused, h.Vm.Notice.Text);
        Assert.Equal([string.Empty, "new", "new"], Asked(h.Session));
        Assert.Empty(h.Events);
    }
}
