// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Workspace;

public sealed class WorkspaceSearchDisposeTests
{
    [SingleThreadFact]
    public async Task SignOut_StopsAPendingAndARunningSearch()
    {
        FakeHistoryServer server = new(ConversationKind.PublicChannel);
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        CancellationToken running = default;
        int asked = 0;
        TaskCompletionSource<MessageSearchPage> never = new();
        _ = server.Session.Search.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
            .ReturnsForAnyArgs(call =>
            {
                asked++;
                running = (CancellationToken)call[7];
                return never.Task;
            });
        RoomMessageSearchViewModel inRoom = vm.MessageTimeline.InChatSearch;
        inRoom.Query = "older";
        Task searching = inRoom.ExecuteCommand.ExecuteAsync(null);
        SidebarMessageSearchViewModel sidebar = vm.ConversationList.MessageSearch;
        sidebar.SetQuery("older");
        Task pending = sidebar.Settled;

        await vm.DisposeAsync().ConfigureAwait(true);
        server.Time.Advance(SidebarMessageSearchViewModel.Debounce);

        // Asserted first: a search that was not stopped never ends, and waiting for it would hang.
        Assert.True(running.IsCancellationRequested);
        Assert.Equal(1, asked);
        await pending.ConfigureAwait(true);
        Assert.False(sidebar.IsSearching);
        Assert.False(inRoom.IsSearching);
        never.SetResult(new MessageSearchPage(OpStatus.Fault, []));
        await searching.ConfigureAwait(true);
        Assert.False(inRoom.HasFailed);
    }
}
