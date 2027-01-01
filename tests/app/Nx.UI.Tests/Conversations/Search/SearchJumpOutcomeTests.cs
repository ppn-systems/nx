// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Conversations.Search;

/// <summary>What each search says when a hit does not open.</summary>
public sealed class SearchJumpOutcomeTests
{
    private const int Old = 10;
    private const int Older = 60;

    private static readonly LocalizationService s_loc = new();

    public enum Failure
    {
        Gone,
        RoomGone,
        Forbidden,
        RateLimited,
        Fault,
        TimedOut,
        Disconnected,
    }

    [SingleThreadTheory]
    [InlineData(true, Failure.Gone)]
    [InlineData(true, Failure.RoomGone)]
    [InlineData(true, Failure.Forbidden)]
    [InlineData(true, Failure.RateLimited)]
    [InlineData(true, Failure.Fault)]
    [InlineData(true, Failure.TimedOut)]
    [InlineData(true, Failure.Disconnected)]
    [InlineData(false, Failure.Gone)]
    [InlineData(false, Failure.RoomGone)]
    [InlineData(false, Failure.Forbidden)]
    [InlineData(false, Failure.RateLimited)]
    [InlineData(false, Failure.Fault)]
    [InlineData(false, Failure.TimedOut)]
    [InlineData(false, Failure.Disconnected)]
    public async Task Jump_ThatDoesNotOpen_SaysWhy_KeepsTheResults_AndTheNextClickTriesAgain(bool sidebar, Failure failure)
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Search search = await Search.RunAsync(server, vm, sidebar).ConfigureAwait(true);
        server.Next.Enqueue(Answer(failure));

        search.Jump(Old);

        string expected = failure switch
        {
            Failure.Gone or Failure.RoomGone => s_loc.SearchMessageUnavailable,
            Failure.Forbidden => s_loc.OmnichannelErrorNoPermission,
            Failure.RateLimited => s_loc.RateLimitedNotice,
            Failure.TimedOut or Failure.Disconnected => s_loc.ActionUnconfirmedNotice,
            Failure.Fault or _ => s_loc.ActionFailedNotice,
        };
        Assert.Equal(expected, search.Notice);
        Assert.Equal(2, search.Count);

        TaskCompletionSource<RoomHistoryPage> again = new();
        server.Next.Enqueue(again.Task);
        search.Jump(Old);

        Assert.Equal(string.Empty, search.Notice);
        Assert.Equal(2, server.Asked.Count);
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Jump_Overtaken_SaysNothing_AlsoWhenItFails_AndLeavesTheNewerNotice(bool sidebar)
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Search search = await Search.RunAsync(server, vm, sidebar).ConfigureAwait(true);
        TaskCompletionSource<RoomHistoryPage> first = new();
        TaskCompletionSource<RoomHistoryPage> second = new();
        TaskCompletionSource<RoomHistoryPage> third = new();
        server.Next.Enqueue(first.Task);
        server.Next.Enqueue(second.Task);
        server.Next.Enqueue(third.Task);

        search.Jump(Old);
        search.Jump(Older);
        second.SetResult(new RoomHistoryPage(OpStatus.RateLimited, false, []));
        first.SetException(new TimeoutException());

        Assert.Equal(s_loc.RateLimitedNotice, search.Notice);

        search.Jump(Old);
        search.Jump(Older);
        third.SetResult(new RoomHistoryPage(OpStatus.Fault, false, []));

        Assert.Equal(string.Empty, search.Notice);
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Jump_InAnOverseenRoom_AsksNothing_AndDoesNotSayTheMessageIsGone(bool sidebar)
    {
        HistoryServerDouble server = new(ConversationKind.PublicChannel, oversee: true);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Search search = await Search.RunAsync(server, vm, sidebar).ConfigureAwait(true);
        int asked = server.Asked.Count;

        search.Jump(Old);

        Assert.Equal(asked, server.Asked.Count);
        Assert.Equal(s_loc.OmnichannelErrorNoPermission, search.Notice);
    }

    [SingleThreadTheory]
    [InlineData(7, 7)]
    [InlineData(7, 8)]
    public async Task Jump_WhileTheRoomOfAnEarlierClickStillLoads_ArrivesAtTheLastOne(int first, int second)
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        TaskCompletionSource<IReadOnlyList<ChatMessageItem>> opening = SlowOtherRoom(server);
        SidebarMessageSearchViewModel search = await SearchElsewhereAsync(server, vm).ConfigureAwait(true);
        List<Guid> scrolled = [];
        TaskCompletionSource shown = new();
        vm.MessageTimeline.ScrollToEntryRequested += entry =>
        {
            Guid id = ((MessageEntryViewModel)entry).MessageId;
            scrolled.Add(id);
            if (id == Elsewhere(second).MessageId)
            {
                _ = shown.TrySetResult();
            }
        };
        int asked = server.Asked.Count;

        Click(search, first);
        Click(search, second);
        opening.SetResult([Elsewhere(7), Elsewhere(8)]);

        await shown.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Equal([Elsewhere(second).MessageId], scrolled);
        Assert.Equal(asked, server.Asked.Count);
        Assert.Equal(string.Empty, search.Notice);
    }

    [SingleThreadTheory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Jump_WhoseRoomWasLeftWhileItOpened_SaysNothing(int clicks)
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        TaskCompletionSource<IReadOnlyList<ChatMessageItem>> opening = SlowOtherRoom(server);
        SidebarMessageSearchViewModel search = await SearchElsewhereAsync(server, vm).ConfigureAwait(true);
        int asked = server.Asked.Count;

        for (int i = 0; i < clicks; i++)
        {
            Click(search, 7);
        }

        await vm.SelectRoomAsync(HistoryServerDouble.Room).ConfigureAwait(true);
        opening.SetResult([Elsewhere(7)]);
        // The clicks resume through the test's own queue: let it run dry before looking.
        for (int i = 0; i < 100; i++)
        {
            await Task.Yield();
        }

        Assert.Equal(string.Empty, search.Notice);
        Assert.Equal(asked, server.Asked.Count);
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Jump_WhoseRoomIsLeftBeforeTheAnswer_SaysNothing(bool sidebar)
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Search search = await Search.RunAsync(server, vm, sidebar).ConfigureAwait(true);
        TaskCompletionSource<RoomHistoryPage> page = new();
        server.Next.Enqueue(page.Task);

        search.Jump(Old);
        await vm.SelectRoomAsync(HistoryServerDouble.OtherRoom).ConfigureAwait(true);
        page.SetResult(new RoomHistoryPage(OpStatus.Fault, false, []));

        Assert.Equal(string.Empty, sidebar ? vm.ConversationList.MessageSearch.Notice : vm.MessageTimeline.InChatSearch.Notice);
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Jump_ToAMessageTakenAwayWhileItWasAskedFor_SaysItIsGone(bool sidebar)
    {
        HistoryServerDouble server = new(ConversationKind.PublicChannel);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Search search = await Search.RunAsync(server, vm, sidebar).ConfigureAwait(true);
        TaskCompletionSource<RoomHistoryPage> page = new();
        server.Next.Enqueue(page.Task);

        search.Jump(Old);
        ((IRoomHistoryWorkspaceSession)server.Session).HistoryRemoved += Raise.Event<Action<RoomHistoryRemoval>>(
            new RoomHistoryRemoval(HistoryServerDouble.Room, 0, [server.All[Old].MessageId]));
        page.SetResult(new RoomHistoryPage(OpStatus.Ok, false, [server.All[Old]]));

        Assert.Equal(s_loc.SearchMessageUnavailable, search.Notice);
    }

    private static ChatMessageItem Elsewhere(int index) => HistoryServerDouble.Message(HistoryServerDouble.OtherRoom, index);

    private static TaskCompletionSource<IReadOnlyList<ChatMessageItem>> SlowOtherRoom(HistoryServerDouble server)
    {
        TaskCompletionSource<IReadOnlyList<ChatMessageItem>> opening = new();
        _ = server.Session.LoadMessagesAsync(HistoryServerDouble.OtherRoom, Arg.Any<CancellationToken>()).Returns(opening.Task);
        return opening;
    }

    private static async Task<SidebarMessageSearchViewModel> SearchElsewhereAsync(HistoryServerDouble server, WorkspaceViewModel vm)
    {
        _ = server.Session.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult(new MessageSearchPage(OpStatus.Ok, [Elsewhere(7), Elsewhere(8)])));
        SidebarMessageSearchViewModel search = vm.ConversationList.MessageSearch;
        search.SetQuery("older");
        server.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await search.Settled.ConfigureAwait(true);
        return search;
    }

    private static void Click(SidebarMessageSearchViewModel search, int index)
        => search.Results.Single(h => h.MessageId == Elsewhere(index).MessageId).JumpCommand.Execute(null);

    private static Task<RoomHistoryPage> Answer(Failure failure) => failure switch
    {
        Failure.Gone => Task.FromResult(new RoomHistoryPage(OpStatus.Ok, false, [])),
        Failure.RoomGone => Task.FromResult(new RoomHistoryPage(OpStatus.NotFound, false, [])),
        Failure.Forbidden => Task.FromResult(new RoomHistoryPage(OpStatus.Forbidden, false, [])),
        Failure.RateLimited => Task.FromResult(new RoomHistoryPage(OpStatus.RateLimited, false, [])),
        Failure.TimedOut => Task.FromException<RoomHistoryPage>(new TimeoutException()),
        Failure.Disconnected => Task.FromException<RoomHistoryPage>(new IOException("closed", new SocketException())),
        Failure.Fault or _ => Task.FromResult(new RoomHistoryPage(OpStatus.Fault, false, [])),
    };

    private sealed class Search
    {
        private readonly HistoryServerDouble _server;
        private readonly SidebarMessageSearchViewModel? _sidebar;
        private readonly RoomMessageSearchViewModel? _inRoom;

        private Search(HistoryServerDouble server, SidebarMessageSearchViewModel? sidebar, RoomMessageSearchViewModel? inRoom)
        {
            _server = server;
            _sidebar = sidebar;
            _inRoom = inRoom;
        }

        public string Notice => _sidebar?.Notice ?? _inRoom!.Notice;

        public int Count => _sidebar?.Results.Count ?? _inRoom!.Results.Count;

        public static async Task<Search> RunAsync(HistoryServerDouble server, WorkspaceViewModel vm, bool sidebar)
        {
            _ = server.Session.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
                .ReturnsForAnyArgs(Task.FromResult(new MessageSearchPage(OpStatus.Ok, [server.All[Old], server.All[Older]])));
            if (sidebar)
            {
                SidebarMessageSearchViewModel search = vm.ConversationList.MessageSearch;
                search.SetQuery("older");
                server.Time.Advance(SidebarMessageSearchViewModel.Debounce);
                await search.Settled.ConfigureAwait(true);
                return new Search(server, search, null);
            }

            RoomMessageSearchViewModel inRoom = vm.MessageTimeline.InChatSearch;
            inRoom.Query = "older";
            await inRoom.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            return new Search(server, null, inRoom);
        }

        public void Jump(int index)
        {
            Guid id = _server.All[index].MessageId;
            if (_sidebar is not null)
            {
                foreach (SidebarMessageHitViewModel hit in _sidebar.Results)
                {
                    if (hit.MessageId == id)
                    {
                        hit.JumpCommand.Execute(null);
                    }
                }

                return;
            }

            foreach (RoomSearchHitViewModel hit in _inRoom!.Results)
            {
                if (hit.MessageId == id)
                {
                    hit.JumpCommand.Execute(null);
                }
            }
        }
    }
}
