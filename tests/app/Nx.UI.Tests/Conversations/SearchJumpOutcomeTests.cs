// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Conversations;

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
        private readonly RoomInChatSearchViewModel? _inRoom;

        private Search(HistoryServerDouble server, SidebarMessageSearchViewModel? sidebar, RoomInChatSearchViewModel? inRoom)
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

            RoomInChatSearchViewModel inRoom = vm.MessageTimeline.InChatSearch;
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
