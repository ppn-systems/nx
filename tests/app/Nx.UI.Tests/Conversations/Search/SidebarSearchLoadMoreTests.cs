// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Conversations.Search;

/// <summary>The further pages of the search over all rooms, and what both searches say while more can be asked for.</summary>
public sealed class SidebarSearchLoadMoreTests
{
    private const int Size = SidebarMessageSearchViewModel.PageSize;

    // A room that is in no section of the member: its hits are not shown.
    private static readonly Guid s_unlisted = Guid.Parse("01930000-0000-7000-8000-00000000d4ff");

    [SingleThreadTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(Size)]
    public async Task LoadMore_AsksBelowTheLastHitTheServerReturned_AndAppends(int leftOut)
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        ChatMessageItem[] first = scene.Page(100, Size);
        for (int i = Size - leftOut; i < Size; i++)
        {
            first[i] = first[i] with { RoomId = s_unlisted };
        }

        ChatMessageItem[] second = scene.Page(40, 3);
        scene.Answers(new MessageSearchPage(OpStatus.Ok, first), new MessageSearchPage(OpStatus.Ok, second));

        await scene.SearchAsync("older").ConfigureAwait(true);

        Assert.Equal(Size - leftOut, scene.Search.Results.Count);
        Assert.True(scene.Search.CanLoadMore);
        Assert.False(scene.Search.HasNoResults);

        await scene.LoadMoreAsync().ConfigureAwait(true);

        Assert.Equal(new MessageSearchCursor(first[^1].CreatedAtUtc, first[^1].MessageId), scene.Asked[^1]);
        Assert.Equal(
            [.. first.Take(Size - leftOut).Select(static m => m.MessageId), .. second.Select(static m => m.MessageId)],
            scene.Hits);
        Assert.False(scene.Search.CanLoadMore);
        Assert.False(scene.Search.HasNoResults);
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FurtherPageThatFails_KeepsWhatIsShown_AndIsAskedForAgain(bool byRetry)
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        ChatMessageItem[] first = scene.Page(100, Size);
        scene.Answers(
            new MessageSearchPage(OpStatus.Ok, first),
            new MessageSearchPage(OpStatus.Fault, []),
            new MessageSearchPage(OpStatus.Ok, scene.Page(40, 2)));
        await scene.SearchAsync("older").ConfigureAwait(true);

        await scene.LoadMoreAsync().ConfigureAwait(true);

        Assert.True(scene.Search.HasFailed);
        Assert.True(scene.Search.CanLoadMore);
        Assert.Equal(Size, scene.Search.Results.Count);

        if (byRetry)
        {
            scene.Search.RetryCommand.Execute(null);
            scene.Server.Time.Advance(TimeSpan.Zero);
            await scene.Search.Settled.ConfigureAwait(true);
        }
        else
        {
            await scene.LoadMoreAsync().ConfigureAwait(true);
        }

        Assert.False(scene.Search.HasFailed);
        Assert.Equal(Size + 2, scene.Search.Results.Count);
        Assert.Equal(new MessageSearchCursor(first[^1].CreatedAtUtc, first[^1].MessageId), scene.Asked[^1]);
    }

    [SingleThreadFact]
    public async Task NewerQuery_OvertakesAPageUnderWay()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        TaskCompletionSource<MessageSearchPage> page = new();
        ChatMessageItem[] newer = scene.Page(20, 1);
        scene.Answers(
            Task.FromResult(new MessageSearchPage(OpStatus.Ok, scene.Page(100, Size))),
            page.Task,
            Task.FromResult(new MessageSearchPage(OpStatus.Ok, newer)));
        await scene.SearchAsync("older").ConfigureAwait(true);
        scene.Search.LoadMoreCommand.Execute(null);
        Task loading = scene.Search.Settled;

        scene.Search.SetQuery("newer");

        // No page of the earlier query can be asked for while the new one waits.
        Assert.False(scene.Search.CanLoadMore);
        scene.Server.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await scene.Search.Settled.ConfigureAwait(true);
        page.SetResult(new MessageSearchPage(OpStatus.Ok, scene.Page(40, Size)));
        await loading.ConfigureAwait(true);

        Assert.Equal([newer[0].MessageId], scene.Hits);
        Assert.False(scene.Search.CanLoadMore);
    }

    [SingleThreadFact]
    public async Task LoadMore_PressedAgainWhileThePageIsUnderWay_AsksOnce()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        TaskCompletionSource<MessageSearchPage> page = new();
        scene.Answers(Task.FromResult(new MessageSearchPage(OpStatus.Ok, scene.Page(100, Size))), page.Task);
        await scene.SearchAsync("older").ConfigureAwait(true);

        scene.Search.LoadMoreCommand.Execute(null);
        scene.Server.Time.Advance(TimeSpan.Zero);
        scene.Search.LoadMoreCommand.Execute(null);
        scene.Server.Time.Advance(TimeSpan.Zero);
        page.SetResult(new MessageSearchPage(OpStatus.Ok, scene.Page(40, 2)));
        await scene.Search.Settled.ConfigureAwait(true);

        Assert.Equal(2, scene.Asked.Count);
        Assert.Equal(Size + 2, scene.Search.Results.Count);
    }

    [SingleThreadFact]
    public async Task FullPageOfWhichAllLeftBeforeItArrived_DoesNotSayNothingWasFound()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        TaskCompletionSource<MessageSearchPage> page = new();
        scene.Answers(page.Task);
        ChatMessageItem[] first = scene.Page(100, Size);
        RoomMessageSearchViewModel inRoom = scene.Vm.MessageTimeline.InChatSearch;
        inRoom.Query = "older";
        Task searching = inRoom.ExecuteCommand.ExecuteAsync(null);

        ((IRoomHistoryWorkspaceSession)scene.Server.Session).HistoryRemoved +=
            Raise.Event<Action<RoomHistoryRemoval>>(new RoomHistoryRemoval(HistoryServerDouble.Room, first[0].RoomSeq, []));
        page.SetResult(new MessageSearchPage(OpStatus.Ok, first));
        await searching.ConfigureAwait(true);

        Assert.Empty(inRoom.Results);
        Assert.True(inRoom.CanLoadMore);
        Assert.False(inRoom.HasNoResults);
    }

    // The view reads the hint when it is told to: the last telling must carry the last answer.
    [SingleThreadFact]
    public async Task InRoomSearch_AsksTooShort_AfterAFullPage_TellsTheViewTheHintIsBack()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Answers(new MessageSearchPage(OpStatus.Ok, scene.Page(100, Size)));
        RoomMessageSearchViewModel inRoom = scene.Vm.MessageTimeline.InChatSearch;
        inRoom.Query = "older";
        await inRoom.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
        inRoom.Query = "a";
        bool told = false;
        inRoom.PropertyChanged += (_, e) => told = e.PropertyName == nameof(RoomMessageSearchViewModel.ShowHint) ? inRoom.ShowHint : told;

        await inRoom.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(told);
    }

    [SingleThreadFact]
    public async Task EveryShownHitLeaves_WhileMoreCanBeAskedFor_NeitherSearchSaysNothingWasFound()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        ChatMessageItem[] first = scene.Page(100, Size);
        scene.Answers(new MessageSearchPage(OpStatus.Ok, first));
        await scene.SearchAsync("older").ConfigureAwait(true);
        RoomMessageSearchViewModel inRoom = scene.Vm.MessageTimeline.InChatSearch;
        inRoom.Query = "older";
        await inRoom.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        ((IRoomHistoryWorkspaceSession)scene.Server.Session).HistoryRemoved +=
            Raise.Event<Action<RoomHistoryRemoval>>(new RoomHistoryRemoval(HistoryServerDouble.Room, first[^1].RoomSeq + 1000, []));

        Assert.Empty(scene.Search.Results);
        Assert.False(scene.Search.HasNoResults);
        Assert.True(scene.Search.CanLoadMore);
        Assert.Empty(inRoom.Results);
        Assert.False(inRoom.HasNoResults);
        Assert.True(inRoom.CanLoadMore);
        Assert.False(inRoom.ShowHint);

        await inRoom.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(new MessageSearchCursor(first[^1].CreatedAtUtc, first[^1].MessageId), scene.Asked[^1]);
    }

    private sealed class Scene : IAsyncDisposable
    {
        private Scene(HistoryServerDouble server, WorkspaceViewModel vm)
        {
            this.Server = server;
            this.Vm = vm;
        }

        public HistoryServerDouble Server { get; }

        public WorkspaceViewModel Vm { get; }

        public SidebarMessageSearchViewModel Search => this.Vm.ConversationList.MessageSearch;

        public Guid[] Hits => [.. this.Search.Results.Select(static h => h.MessageId)];

        public List<MessageSearchCursor?> Asked { get; } = [];

        [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The scene disposes it.")]
        public static async Task<Scene> OpenAsync()
        {
            HistoryServerDouble server = new(ConversationKind.PublicChannel);
            return new Scene(server, await server.OpenAsync().ConfigureAwait(true));
        }

        // Newest first, as the server answers.
        public ChatMessageItem[] Page(int newest, int count)
            => [.. Enumerable.Range(0, count).Select(i => this.Server.All[newest - i])];

        public void Answers(params MessageSearchPage[] pages)
            => this.Answers([.. pages.Select(Task.FromResult)]);

        public void Answers(params Task<MessageSearchPage>[] pages)
        {
            Queue<Task<MessageSearchPage>> next = new(pages);
            _ = this.Server.Session.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
                .ReturnsForAnyArgs(call =>
                {
                    this.Asked.Add((MessageSearchCursor?)call[6]);
                    return next.Count > 1 ? next.Dequeue() : next.Peek();
                });
        }

        public async Task SearchAsync(string query)
        {
            this.Search.SetQuery(query);
            this.Server.Time.Advance(SidebarMessageSearchViewModel.Debounce);
            await this.Search.Settled.ConfigureAwait(true);
        }

        public async Task LoadMoreAsync()
        {
            this.Search.LoadMoreCommand.Execute(null);
            this.Server.Time.Advance(TimeSpan.Zero);
            await this.Search.Settled.ConfigureAwait(true);
        }

        public ValueTask DisposeAsync() => this.Vm.DisposeAsync();
    }
}
