// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Conversations.Search;

/// <summary>What leaves the member's view leaves the results of both searches, through the session and its events.</summary>
public sealed class SearchRemovalWiringTests
{
    // On screen, older than the rows held, and in a room that is never opened.
    private const int Shown = 440;
    private const int Old = 10;

    public enum Recalled
    {
        ByAnother,
        ByTheMember,
    }

    [SingleThreadTheory]
    [InlineData(Recalled.ByAnother)]
    [InlineData(Recalled.ByTheMember)]
    public async Task Recall_Pushed_LeavesBothSearches_AlsoOfARoomThatIsNotLoaded(Recalled by)
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.SearchBothAsync().ConfigureAwait(true);

        scene.Push(Recall(scene.Server.All[Old]) with { IsMine = by == Recalled.ByTheMember });

        Assert.Equal([scene.Id(Shown), scene.Elsewhere.MessageId], scene.SidebarHits);
        Assert.Equal([scene.Id(Shown)], scene.InRoomHits);

        scene.Push(Recall(scene.Elsewhere) with { IsMine = by == Recalled.ByTheMember });

        Assert.Equal([scene.Id(Shown)], scene.SidebarHits);
        Assert.False(scene.Sidebar.HasNoResults);
    }

    // The change of a message older than the newest page is only among the changes of the catch-up.
    [SingleThreadFact]
    public async Task Recall_LearnedByTheCatchUp_LeavesBothSearches()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.SearchBothAsync().ConfigureAwait(true);
        _ = scene.Server.Session.SyncedChanges(FakeHistoryServer.Room).Returns([Recall(scene.Server.All[Old])]);

        await scene.Vm.InitializeAsync().ConfigureAwait(true);

        Assert.Equal([scene.Id(Shown), scene.Elsewhere.MessageId], scene.SidebarHits);
        Assert.Equal([scene.Id(Shown)], scene.InRoomHits);
    }

    [SingleThreadFact]
    public async Task Recall_LearnedByOpeningTheRoom_LeavesTheSidebarSearch()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.SearchBothAsync().ConfigureAwait(true);
        _ = scene.Server.Session.LoadMessagesAsync(FakeHistoryServer.OtherRoom, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Recall(scene.Elsewhere)]));

        await scene.Vm.SelectRoomAsync(FakeHistoryServer.OtherRoom).ConfigureAwait(true);

        Assert.Equal([scene.Id(Old), scene.Id(Shown)], scene.SidebarHits);
    }

    // The first load of the room is its newest page, which need not have the recalled message.
    [SingleThreadFact]
    public async Task Recall_AmongTheCatchUpChangesOfARoomOpenedLater_LeavesTheSidebarSearch()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.SearchBothAsync().ConfigureAwait(true);
        _ = scene.Server.Session.SyncedChanges(FakeHistoryServer.OtherRoom).Returns([Recall(scene.Elsewhere)]);
        _ = scene.Server.Session.LoadMessagesAsync(FakeHistoryServer.OtherRoom, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([FakeHistoryServer.Message(FakeHistoryServer.OtherRoom, 9)]));

        await scene.Vm.SelectRoomAsync(FakeHistoryServer.OtherRoom).ConfigureAwait(true);

        Assert.Equal([scene.Id(Old), scene.Id(Shown)], scene.SidebarHits);
    }

    [SingleThreadFact]
    public async Task LastHitLeaving_WhileASearchIsUnderWay_DoesNotSayNothingWasFound()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.SearchBothAsync().ConfigureAwait(true);
        TaskCompletionSource<MessageSearchPage> page = new();
        _ = scene.Server.Session.Search.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
            .ReturnsForAnyArgs(page.Task);
        scene.Sidebar.SetQuery("newer");
        scene.InRoom.Query = "newer";
        Task searching = scene.InRoom.ExecuteCommand.ExecuteAsync(null);

        scene.Push(Recall(scene.Server.All[Old]));
        scene.Push(Recall(scene.Server.All[Shown]));
        scene.Push(Recall(scene.Elsewhere));

        Assert.Empty(scene.SidebarHits);
        Assert.False(scene.Sidebar.HasNoResults);
        Assert.Empty(scene.InRoomHits);
        Assert.False(scene.InRoom.HasNoResults);
        page.SetResult(new MessageSearchPage(OpStatus.Ok, []));
        await searching.ConfigureAwait(true);
    }

    [SingleThreadFact]
    public async Task HiddenForMe_Here_LeavesBothSearches()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.SearchBothAsync().ConfigureAwait(true);
        _ = scene.Server.Session.MessageActions.HideMessageForMeAsync(default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));

        scene.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()
            .Single(m => m.MessageId == scene.Id(Shown))
            .DeleteForMeCommand.Execute(null);

        Assert.Equal([scene.Id(Old), scene.Elsewhere.MessageId], scene.SidebarHits);
        Assert.Equal([scene.Id(Old)], scene.InRoomHits);
    }

    [SingleThreadFact]
    public async Task HiddenForMe_Elsewhere_LeavesBothSearches_AlsoWhenNoRowOfItIsHeld()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.SearchBothAsync().ConfigureAwait(true);

        scene.Hide(new RoomHistoryRemoval(FakeHistoryServer.Room, 0, [scene.Id(Old)]));

        Assert.Equal([scene.Id(Shown), scene.Elsewhere.MessageId], scene.SidebarHits);
        Assert.Equal([scene.Id(Shown)], scene.InRoomHits);
    }

    [SingleThreadFact]
    public async Task HistoryCleared_Elsewhere_LeavesBothSearches()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.SearchBothAsync().ConfigureAwait(true);

        scene.Hide(new RoomHistoryRemoval(FakeHistoryServer.Room, scene.Server.All[Old].RoomSeq, []));

        Assert.Equal([scene.Id(Shown), scene.Elsewhere.MessageId], scene.SidebarHits);
        Assert.Equal([scene.Id(Shown)], scene.InRoomHits);
    }

    [SingleThreadFact]
    public async Task HistoryCleared_Here_LeavesBothSearches_AndSaysNothingWasFound()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.SearchBothAsync().ConfigureAwait(true);
        _ = scene.Server.Session.RoomPreferences.ClearRoomHistoryAsync(default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));

        await scene.Vm.Room.RoomActions.ClearHistoryCommand.ThenConfirmAsync(scene.Vm.Room.RoomActions.Confirmation).ConfigureAwait(true);

        Assert.Equal([scene.Elsewhere.MessageId], scene.SidebarHits);
        Assert.Empty(scene.InRoomHits);
        Assert.True(scene.InRoom.HasNoResults);
    }

    public enum Gone
    {
        LeftHere,
        RemovedByOthers,
        Deleted,
        MissingFromTheList,
    }

    [SingleThreadTheory]
    [InlineData(Gone.LeftHere)]
    [InlineData(Gone.RemovedByOthers)]
    [InlineData(Gone.Deleted)]
    [InlineData(Gone.MissingFromTheList)]
    public async Task RoomNoLongerTheMembers_LeavesBothSearches(Gone how)
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.SearchBothAsync().ConfigureAwait(true);

        switch (how)
        {
            case Gone.LeftHere:
                _ = scene.Server.Session.RoomPreferences.LeaveRoomAsync(default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
                await scene.Vm.Room.RoomActions.LeaveCommand.ThenConfirmAsync(scene.Vm.Room.RoomActions.Confirmation).ConfigureAwait(true);
                break;
            case Gone.RemovedByOthers:
            case Gone.Deleted:
                scene.Server.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(FakeHistoryServer.Room, how == Gone.Deleted);
                break;
            case Gone.MissingFromTheList:
            default:
                IReadOnlyList<ConversationRoomItem> rest = [FakeHistoryServer.RoomItem(FakeHistoryServer.OtherRoom, ConversationKind.PublicChannel)];
                _ = scene.Server.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rest));
                _ = scene.Server.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rest));
                await scene.Vm.InitializeAsync().ConfigureAwait(true);
                break;
        }

        Assert.Equal([scene.Elsewhere.MessageId], scene.SidebarHits);
        Assert.Empty(scene.InRoomHits);
    }

    [SingleThreadFact]
    public async Task RoomNotOpen_Removed_LeavesTheSidebarSearch()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.SearchBothAsync().ConfigureAwait(true);

        scene.Server.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(FakeHistoryServer.OtherRoom, false);

        Assert.Equal([scene.Id(Old), scene.Id(Shown)], scene.SidebarHits);
    }

    [SingleThreadFact]
    public async Task EveryHitRecalled_TheSidebarSaysNothingWasFound()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.SearchBothAsync().ConfigureAwait(true);

        scene.Push(Recall(scene.Server.All[Old]));
        scene.Push(Recall(scene.Server.All[Shown]));
        scene.Push(Recall(scene.Elsewhere));

        Assert.Empty(scene.SidebarHits);
        Assert.True(scene.Sidebar.HasNoResults);
        Assert.True(scene.InRoom.HasNoResults);
    }

    [SingleThreadFact]
    public async Task AnswerThatArrivesAfterTheRecall_DoesNotShowTheMessage()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        TaskCompletionSource<MessageSearchPage> sidebar = new();
        TaskCompletionSource<MessageSearchPage> inRoom = new();
        _ = scene.Server.Session.Search.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
            .ReturnsForAnyArgs(call => (Guid)call[0] == Guid.Empty ? sidebar.Task : inRoom.Task);
        scene.Sidebar.SetQuery("older");
        scene.Server.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        scene.InRoom.Query = "older";
        Task searching = scene.InRoom.ExecuteCommand.ExecuteAsync(null);

        scene.Push(Recall(scene.Server.All[Old]));
        sidebar.SetResult(new MessageSearchPage(OpStatus.Ok, [scene.Server.All[Old], scene.Server.All[Shown]]));
        inRoom.SetResult(new MessageSearchPage(OpStatus.Ok, [scene.Server.All[Old], scene.Server.All[Shown]]));
        await scene.Sidebar.Settled.ConfigureAwait(true);
        await searching.ConfigureAwait(true);

        Assert.Equal([scene.Id(Shown)], scene.SidebarHits);
        Assert.Equal([scene.Id(Shown)], scene.InRoomHits);
    }

    private static ChatMessageItem Recall(ChatMessageItem message)
        => message with { IsRecalled = true, Body = string.Empty, ModSeq = 100_000 };

    private sealed class Scene : IAsyncDisposable
    {
        private Scene(FakeHistoryServer server, WorkspaceViewModel vm)
        {
            this.Server = server;
            this.Vm = vm;
        }

        public FakeHistoryServer Server { get; }

        public WorkspaceViewModel Vm { get; }

        public ChatMessageItem Elsewhere { get; } = FakeHistoryServer.Message(FakeHistoryServer.OtherRoom, 7);

        public SidebarMessageSearchViewModel Sidebar => this.Vm.ConversationList.MessageSearch;

        public RoomMessageSearchViewModel InRoom => this.Vm.MessageTimeline.InChatSearch;

        public Guid[] SidebarHits => [.. this.Sidebar.Results.Select(static h => h.MessageId)];

        public Guid[] InRoomHits => [.. this.InRoom.Results.Select(static h => h.MessageId)];

        [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The scene disposes it.")]
        public static async Task<Scene> OpenAsync()
        {
            FakeHistoryServer server = new(ConversationKind.PublicChannel);
            return new Scene(server, await server.OpenAsync().ConfigureAwait(true));
        }

        public Guid Id(int index) => this.Server.All[index].MessageId;

        public async Task SearchBothAsync()
        {
            ChatMessageItem old = this.Server.All[Old];
            ChatMessageItem shown = this.Server.All[Shown];
            _ = this.Server.Session.Search.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
                .ReturnsForAnyArgs(call => Task.FromResult(new MessageSearchPage(
                    OpStatus.Ok,
                    (Guid)call[0] == Guid.Empty ? [old, shown, this.Elsewhere] : [old, shown])));
            this.Sidebar.SetQuery("older");
            this.Server.Time.Advance(SidebarMessageSearchViewModel.Debounce);
            await this.Sidebar.Settled.ConfigureAwait(true);
            this.InRoom.Query = "older";
            await this.InRoom.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal([old.MessageId, shown.MessageId, this.Elsewhere.MessageId], this.SidebarHits);
            Assert.Equal([old.MessageId, shown.MessageId], this.InRoomHits);
        }

        public void Push(ChatMessageItem message)
            => this.Server.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(message);

        public void Hide(RoomHistoryRemoval removal)
            => this.Server.Session.HistoryRemoved += Raise.Event<Action<RoomHistoryRemoval>>(removal);

        public ValueTask DisposeAsync() => this.Vm.DisposeAsync();
    }
}
