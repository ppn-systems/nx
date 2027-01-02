// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;
using State = Nx.UI.ViewModels.Workspace.Conversations.ConversationListEmptyState;

namespace Nx.UI.Tests.Conversations;

/// <summary>What the conversation list says when it has nothing to show.</summary>
public sealed class ConversationListEmptyStateTests
{
    private readonly EmptyListSession _server = new();

    [Fact]
    public async Task TheFirstLoad_SaysLoading_UntilTheServerAnswers()
    {
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> answer = _server.Holds();
        await using WorkspaceViewModel vm = _server.Create();
        List<State> seen = [];
        vm.ConversationList.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ConversationListViewModel.EmptyState))
            {
                seen.Add(vm.ConversationList.EmptyState);
            }
        };

        Task loading = vm.InitializeAsync();
        Assert.Equal(State.Loading, vm.ConversationList.EmptyState);

        answer.SetResult([]);
        await loading.ConfigureAwait(true);

        // No other text flashed before the answer.
        Assert.Equal([State.Loading, State.NoChats], seen);
    }

    [Fact]
    public async Task WhileTheStoreIsStillRead_TheListSaysLoading()
    {
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> store = new();
        _ = _server.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(store.Task);
        await using WorkspaceViewModel vm = _server.Create();

        Task loading = vm.InitializeAsync();
        Assert.Equal(State.Loading, vm.ConversationList.EmptyState);

        store.SetResult([]);
        await loading.ConfigureAwait(true);
    }

    [Fact]
    public async Task AStoredList_HasNothingToSay_WhileTheServerIsAsked()
    {
        _server.Stored(EmptyListSession.Chat());
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> answer = _server.Holds();
        await using WorkspaceViewModel vm = _server.Create();

        Task loading = vm.InitializeAsync();
        Assert.Equal(State.None, vm.ConversationList.EmptyState);

        // The inbox has nothing stored, so it waits for the answer.
        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        Assert.Equal(State.Loading, vm.ConversationList.EmptyState);

        answer.SetResult([EmptyListSession.Chat()]);
        await loading.ConfigureAwait(true);
    }

    [Fact]
    public async Task OfflineWithNothingStored_SaysItCouldNotBeLoaded_AndTryAgainAsksTheServer()
    {
        _server.Connect(WorkspaceConnectionState.Reconnecting);
        await using WorkspaceViewModel vm = _server.Create();
        await vm.InitializeAsync().ConfigureAwait(true);
        Assert.Equal(State.LoadFailed, vm.ConversationList.EmptyState);
        _ = await _server.Session.DidNotReceive().LoadRoomsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);

        // Asked again while still offline: the same answer, and no error.
        await vm.ConversationList.RetryLoadCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(State.LoadFailed, vm.ConversationList.EmptyState);

        _ = _server.Connection.ConnectionState.Returns(WorkspaceConnectionState.Connected);
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> answer = _server.Holds();
        Task retry = vm.ConversationList.RetryLoadCommand.ExecuteAsync(null);
        Assert.Equal(State.Loading, vm.ConversationList.EmptyState);

        answer.SetResult([]);
        await retry.ConfigureAwait(true);
        Assert.Equal(State.NoChats, vm.ConversationList.EmptyState);
    }

    [Fact]
    public async Task AConnectionLostDuringTheFirstLoad_IsNotAnAnswer()
    {
        // The session then hands back what is stored: nothing, which says nothing about the server.
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> answer = _server.Holds();
        await using WorkspaceViewModel vm = _server.Create();
        Task loading = vm.InitializeAsync();

        _ = _server.Connection.ConnectionState.Returns(WorkspaceConnectionState.Reconnecting);
        answer.SetResult([]);
        await loading.ConfigureAwait(true);

        Assert.Equal(State.LoadFailed, vm.ConversationList.EmptyState);
    }

    [Fact]
    public async Task ALoadThatThrows_SaysItCouldNotBeLoaded_AndTryAgainKeepsItWithoutThrowing()
    {
        _server.Fails();
        await using WorkspaceViewModel vm = _server.Create();

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => vm.InitializeAsync()).ConfigureAwait(true);
        Assert.Equal(State.LoadFailed, vm.ConversationList.EmptyState);

        await vm.ConversationList.RetryLoadCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(State.LoadFailed, vm.ConversationList.EmptyState);
        _ = await _server.Session.Received(2).LoadRoomsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task AfterAFailedLoad_TheReconnectAnswers()
    {
        _server.Connect(WorkspaceConnectionState.Reconnecting);
        await using WorkspaceViewModel vm = _server.Create();
        await vm.InitializeAsync().ConfigureAwait(true);
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> answer = _server.Holds();

        _server.Connect(WorkspaceConnectionState.Connected);
        Assert.Equal(State.Loading, vm.ConversationList.EmptyState);

        answer.SetResult([]);

        Assert.Equal(State.NoChats, vm.ConversationList.EmptyState);
    }

    [Fact]
    public async Task AfterAFailedLoad_AListTheServerPushedForAnswers()
    {
        _server.Fails();
        await using WorkspaceViewModel vm = _server.Create();
        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => vm.InitializeAsync()).ConfigureAwait(true);
        _server.Served();

        _server.Session.Contacts.ContactsChanged += Raise.Event<Action>();

        Assert.Equal(State.NoChats, vm.ConversationList.EmptyState);
    }

    [Fact]
    public async Task AListPushedForThatTheServerDidNotAnswer_IsStillNotLoaded()
    {
        _ = _server.Session.LastRoomListLoadFailed.Returns(true);
        _ = _server.Session.LastConversationListLoadFailed.Returns(true);
        await using WorkspaceViewModel vm = _server.Create();
        await vm.InitializeAsync().ConfigureAwait(true);

        _server.Session.Contacts.ContactsChanged += Raise.Event<Action>();
        Assert.Equal(State.LoadFailed, vm.ConversationList.EmptyState);

        _ = _server.Session.LastRoomListLoadFailed.Returns(false);
        _server.Session.Contacts.ContactsChanged += Raise.Event<Action>();
        Assert.Equal(State.NoChats, vm.ConversationList.EmptyState);
    }

    [Fact]
    public async Task ALaterLoadThatFails_TakesTheAnswerBack_OnlyOnceItHasEnded()
    {
        await using WorkspaceViewModel vm = _server.Create();
        await vm.InitializeAsync().ConfigureAwait(true);

        // A later load changes nothing while it runs.
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> answer = _server.Holds();
        Task again = vm.InitializeAsync();
        Assert.Equal(State.NoChats, vm.ConversationList.EmptyState);
        answer.SetResult([]);
        await again.ConfigureAwait(true);
        _server.Fails();

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => vm.InitializeAsync()).ConfigureAwait(true);

        Assert.Equal(State.LoadFailed, vm.ConversationList.EmptyState);
        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        Assert.Equal(State.LoadFailed, vm.ConversationList.EmptyState);
    }

    [Fact]
    public async Task ATabThatHidesEverything_SaysNothingMatches_AndClearingItBringsTheRowsBack()
    {
        WorkspaceViewModel vm = await this.LoadAsync(EmptyListSession.Chat()).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Assert.Equal(State.None, vm.ConversationList.EmptyState);

        vm.ConversationList.FilterTabs.Single(t => t.Kind == ConversationFilterKind.Unread).SelectCommand.Execute(null);
        Assert.Equal(State.NothingMatches, vm.ConversationList.EmptyState);

        vm.ConversationList.ClearListFiltersCommand.Execute(null);

        Assert.Equal(State.None, vm.ConversationList.EmptyState);
        Assert.Equal(ConversationFilterKind.All, vm.ConversationList.ActiveFilter);
        _ = Assert.Single(vm.ConversationList.Conversations);
    }

    [Fact]
    public async Task ALabelThatHidesEverything_SaysNothingMatches_AndClearingUnchecksIt()
    {
        WorkspaceViewModel vm = await this.LoadAsync(EmptyListSession.Chat()).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        vm.ConversationList.Labels.ApplyLabels([new ConversationLabelItem { LabelId = Guid.Parse("01930000-0000-7000-8000-00000000d001"), Name = "nhãn" }]);

        vm.ConversationList.Labels.Items[0].IsFilterChecked = true;
        Assert.Equal(State.NothingMatches, vm.ConversationList.EmptyState);

        vm.ConversationList.ClearListFiltersCommand.Execute(null);

        Assert.False(vm.ConversationList.Labels.Items[0].IsFilterChecked);
        Assert.Equal(State.None, vm.ConversationList.EmptyState);
    }

    [Fact]
    public async Task ASearch_ThatHidesEverything_SaysNothingMatches_UntilTheSearchResultsTakeOver()
    {
        WorkspaceViewModel vm = await this.LoadAsync(EmptyListSession.Chat()).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        vm.ConversationList.SearchQuery = "z";
        Assert.Equal(State.NothingMatches, vm.ConversationList.EmptyState);

        // From two characters the results cover the list and say their own texts.
        vm.ConversationList.SearchQuery = "zz";
        Assert.Equal(State.None, vm.ConversationList.EmptyState);

        vm.ConversationList.SearchQuery = "z";
        vm.ConversationList.ClearListFiltersCommand.Execute(null);
        Assert.Equal(string.Empty, vm.ConversationList.SearchQuery);
        Assert.Equal(State.None, vm.ConversationList.EmptyState);
    }

    [Fact]
    public async Task TheStrangerFilterWithNoStranger_SaysNothingMatches_AndClearingLeavesIt()
    {
        WorkspaceViewModel vm = await this.LoadAsync(EmptyListSession.Chat()).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        await vm.OpenStrangersFilterCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(State.NothingMatches, vm.ConversationList.EmptyState);

        vm.ConversationList.ClearListFiltersCommand.Execute(null);
        Assert.False(vm.ConversationList.IsStrangersFilterActive);
        Assert.Equal(State.None, vm.ConversationList.EmptyState);
    }

    [Fact]
    public async Task TheStrangerRow_IsSomethingToShow()
    {
        ConversationRoomItem stranger = EmptyListSession.Chat() with { Kind = ConversationKind.Direct, IsStranger = true };
        WorkspaceViewModel vm = await this.LoadAsync(stranger).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Assert.True(vm.ConversationList.ShowStrangersSummaryRow);
        Assert.Empty(vm.ConversationList.Conversations);
        Assert.Equal(State.None, vm.ConversationList.EmptyState);
    }

    [Fact]
    public async Task OnlyHiddenConversations_AreSaidToBeHidden_AndShowingThemListsThem()
    {
        WorkspaceViewModel vm = await this.LoadAsync(EmptyListSession.Chat() with { IsHidden = true }, EmptyListSession.Chat("kênh hai", 2) with { IsHidden = true }).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Assert.Equal(State.AllHidden, vm.ConversationList.EmptyState);

        // With a filter on, the filter is what is said; clearing it leads back.
        vm.ConversationList.FilterTabs.Single(t => t.Kind == ConversationFilterKind.Unread).SelectCommand.Execute(null);
        Assert.Equal(State.NothingMatches, vm.ConversationList.EmptyState);
        vm.ConversationList.ClearListFiltersCommand.Execute(null);
        Assert.Equal(State.AllHidden, vm.ConversationList.EmptyState);

        vm.ConversationList.ToggleShowHiddenConversationsCommand.Execute(null);

        Assert.Equal(State.None, vm.ConversationList.EmptyState);
        Assert.Equal(2, vm.ConversationList.Conversations.Count);
    }

    [Fact]
    public async Task AStrangerWhoIsNotHidden_IsNotAHiddenConversation()
    {
        ConversationRoomItem stranger = EmptyListSession.Chat("Người lạ", 3) with { Kind = ConversationKind.Direct, IsStranger = true };
        WorkspaceViewModel vm = await this.LoadAsync(EmptyListSession.Chat() with { IsHidden = true }, stranger).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        // The stranger has its own row above the empty list.
        Assert.Equal(State.None, vm.ConversationList.EmptyState);
    }

    [Fact]
    public async Task APushedListThatTheConnectionDropped_IsNotAnAnswer()
    {
        await using WorkspaceViewModel vm = _server.Create();
        await vm.InitializeAsync().ConfigureAwait(true);
        _ = _server.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(static async call =>
        {
            await Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>()).ConfigureAwait(false);
            return [];
        });
        _server.Session.Contacts.ContactsChanged += Raise.Event<Action>();
        Assert.Equal(State.NoChats, vm.ConversationList.EmptyState);

        _server.Connect(WorkspaceConnectionState.Reconnecting);

        await WaitUntilAsync(() => vm.ConversationList.EmptyState == State.LoadFailed).ConfigureAwait(true);
    }

    [Fact]
    public async Task ALaterStepThatFails_LeavesTheAnswerTheListGave()
    {
        _ = _server.Session.Labels.LoadLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<IReadOnlyList<ConversationLabelItem>>(new InvalidOperationException("no labels")));
        await using WorkspaceViewModel vm = _server.Create();

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => vm.InitializeAsync()).ConfigureAwait(true);

        Assert.Equal(State.NoChats, vm.ConversationList.EmptyState);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        while (!condition())
        {
            await Task.Delay(10, limit.Token).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AConversationThatLeavesAndOneThatArrives_ChangeTheStateLive()
    {
        ConversationRoomItem chat = EmptyListSession.Chat();
        WorkspaceViewModel vm = await this.LoadAsync(chat).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        _server.Served();
        _server.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(chat.RoomId, false);
        Assert.Equal(State.NoChats, vm.ConversationList.EmptyState);

        _server.Served(EmptyListSession.Chat("kênh hai", 2));
        _server.Session.Contacts.ContactsChanged += Raise.Event<Action>();
        Assert.Equal(State.None, vm.ConversationList.EmptyState);
    }

    [Fact]
    public async Task TheInbox_SaysWhereCustomersAppear_OnlyWithTheRightToReadIt()
    {
        WorkspaceViewModel vm = await this.LoadAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        Assert.Equal(State.None, vm.ConversationList.EmptyState);

        _server.Rights(OmnichannelPermissions.Read);
        Assert.Equal(State.NoCustomerMessages, vm.ConversationList.EmptyState);

        ConversationRoomItem customer = EmptyListSession.Customer();
        _server.Session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(customer);
        Assert.Equal(State.None, vm.ConversationList.EmptyState);

        _server.Session.CustomerConversations.OmnichannelConversationGone += Raise.Event<Action<Guid>>(customer.RoomId);
        Assert.Equal(State.NoCustomerMessages, vm.ConversationList.EmptyState);

        _server.Rights();
        Assert.Equal(State.None, vm.ConversationList.EmptyState);
    }

    private async Task<WorkspaceViewModel> LoadAsync(params ConversationRoomItem[] rooms)
    {
        _server.Served(rooms);
        WorkspaceViewModel vm = _server.Create();
        await vm.InitializeAsync().ConfigureAwait(true);
        return vm;
    }
}
