// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Rooms;

[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomNotifyLevelViewModelTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000c101");

    private sealed class Harness
    {
        public Harness(OpStatus status = OpStatus.Ok, ConversationKind kind = ConversationKind.PublicChannel, NotifyLevel stored = NotifyLevel.Mentions)
        {
            _ = this.Session.SetRoomNotifyLevelAsync(Arg.Any<Guid>(), Arg.Any<NotifyLevel>(), Arg.Any<CancellationToken>()).Returns(status);
            this.Context.ActiveRoom = new ConversationRoomItem
            {
                RoomId = s_roomId,
                Section = WorkspaceSection.InternalChat,
                Kind = kind,
                Title = "kenh",
                NotifyLevel = stored,
            };
            this.Vm = new RoomNotifyLevelViewModel(this.Session, new LocalizationService(), this.Context, this.Context.Find, this.Applied.Add, () => this.Refreshes++);
        }

        public IRoomPreferenceWorkspaceSession Session { get; } = Substitute.For<IRoomPreferenceWorkspaceSession>();

        public FakeActiveRoomContext Context { get; } = new();

        public List<ConversationRoomItem> Applied { get; } = [];

        public int Refreshes { get; private set; }

        public RoomNotifyLevelViewModel Vm { get; }
    }

    [Fact]
    public void Open_UsesTheActiveRoomsStoredLevelAsSelection()
    {
        Harness h = new(stored: NotifyLevel.None);

        h.Vm.OpenCommand.Execute(null);

        Assert.True(h.Vm.IsOpen);
        Assert.Equal(NotifyLevel.None, h.Vm.SelectedLevel);
    }

    [Fact]
    public void Open_DirectRoomStoredMentions_ShowsAllSelected()
    {
        Harness h = new(kind: ConversationKind.Direct, stored: NotifyLevel.Mentions);

        h.Vm.OpenCommand.Execute(null);

        Assert.Equal(NotifyLevel.All, h.Vm.SelectedLevel);
    }

    [Fact]
    public void Open_NoActiveRoom_StaysClosed()
    {
        Harness h = new();
        h.Context.ActiveRoom = null;

        h.Vm.OpenCommand.Execute(null);

        Assert.False(h.Vm.IsOpen);
    }

    [Fact]
    public void Open_OmnichannelRoom_StaysClosed()
    {
        Harness h = new();
        h.Context.IsOmnichannelRoom = true;

        h.Vm.OpenCommand.Execute(null);

        Assert.False(h.Vm.IsOpen);
    }

    [Fact]
    public void MentionsOption_DirectRoom_IsHidden()
        => Assert.False(new Harness(kind: ConversationKind.Direct).Vm.IsMentionsOptionVisible);

    [Fact]
    public void MentionsOption_Channel_IsVisible()
        => Assert.True(new Harness(kind: ConversationKind.PrivateChannel).Vm.IsMentionsOptionVisible);

    [Fact]
    public async Task Confirm_Ok_AppliesRoomWithNewLevelRefreshesListAndCloses()
    {
        Harness h = new();
        h.Vm.OpenCommand.Execute(null);
        h.Vm.SelectLevelCommand.Execute(NotifyLevel.All);

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.Received(1).SetRoomNotifyLevelAsync(s_roomId, NotifyLevel.All, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        ConversationRoomItem applied = Assert.Single(h.Applied);
        Assert.Equal(NotifyLevel.All, applied.NotifyLevel);
        Assert.Equal(1, h.Refreshes);
        Assert.False(h.Vm.IsOpen);
    }

    [Fact]
    public async Task Confirm_ServerRejects_DoesNotApplyAnyChange()
    {
        Harness h = new(OpStatus.Forbidden);
        h.Vm.OpenCommand.Execute(null);
        h.Vm.SelectLevelCommand.Execute(NotifyLevel.None);

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Empty(h.Applied);
        Assert.Equal(0, h.Refreshes);
        Assert.True(h.Vm.IsOpen);
    }

    [Fact]
    public async Task Confirm_SelectionUnchanged_DoesNotCallTheSession()
    {
        Harness h = new();
        h.Vm.OpenCommand.Execute(null);

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.DidNotReceiveWithAnyArgs().SetRoomNotifyLevelAsync(default, default, default).ConfigureAwait(true);
        Assert.Empty(h.Applied);
        Assert.False(h.Vm.IsOpen);
    }

    [Fact]
    public void CurrentLevelText_ResolvesDefaultByRoomKind()
    {
        LocalizationService loc = new();
        Assert.Equal(loc.NotifyLevelOptionMentions, new Harness(kind: ConversationKind.PublicChannel, stored: NotifyLevel.Default).Vm.CurrentLevelText);
        Assert.Equal(loc.NotifyLevelOptionAll, new Harness(kind: ConversationKind.Direct, stored: NotifyLevel.Default).Vm.CurrentLevelText);
        Assert.Equal(loc.NotifyLevelOptionNone, new Harness(stored: NotifyLevel.None).Vm.CurrentLevelText);
    }

    [Fact]
    public async Task Confirm_RefreshesCurrentLevelText()
    {
        Harness h = new();
        List<string?> raised = [];
        h.Vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        h.Vm.OpenCommand.Execute(null);
        h.Vm.SelectLevelCommand.Execute(NotifyLevel.None);

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Contains(nameof(RoomNotifyLevelViewModel.CurrentLevelText), raised);
    }

    [Fact]
    public async Task Confirm_AfterAnotherRoomBecameActive_SetsTheOpenedRoom()
    {
        Harness h = new();
        h.Vm.OpenCommand.Execute(null);
        h.Vm.SelectLevelCommand.Execute(NotifyLevel.None);
        ShowOtherRoom(h.Context);

        Assert.True(h.Vm.IsMentionsOptionVisible);
        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        _ = await h.Session.Received(1).SetRoomNotifyLevelAsync(s_roomId, NotifyLevel.None, Arg.Any<CancellationToken>());
        Assert.Equal(s_roomId, Assert.Single(h.Applied).RoomId);
    }

    [Fact]
    public async Task Confirm_RoomChangedWhileSaving_AppliesOnTheRoomAsItIsThen()
    {
        Harness h = new();
        TaskCompletionSource<OpStatus> answer = new();
        _ = h.Session.SetRoomNotifyLevelAsync(Arg.Any<Guid>(), Arg.Any<NotifyLevel>(), Arg.Any<CancellationToken>()).Returns(answer.Task);
        h.Vm.OpenCommand.Execute(null);
        h.Vm.SelectLevelCommand.Execute(NotifyLevel.None);
        ConversationRoomItem opened = h.Context.ActiveRoom!;

        Task saving = h.Vm.ConfirmCommand.ExecuteAsync(null);
        h.Context.ActiveRoom = opened with { Title = "doi ten" };
        answer.SetResult(OpStatus.Ok);
        await saving.ConfigureAwait(true);

        ConversationRoomItem applied = Assert.Single(h.Applied);
        Assert.Equal("doi ten", applied.Title);
        Assert.Equal(NotifyLevel.None, applied.NotifyLevel);
    }

    [Fact]
    public async Task Confirm_OpenedRoomGoneFromTheList_SendsNothingAndShowsTheFailure()
    {
        Harness h = new();
        h.Vm.OpenCommand.Execute(null);
        h.Vm.SelectLevelCommand.Execute(NotifyLevel.None);
        h.Context.ActiveRoom = null;

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(h.Vm.IsOpen);
        Assert.True(h.Vm.SaveFailed);
        _ = await h.Session.DidNotReceiveWithAnyArgs().SetRoomNotifyLevelAsync(default, default);
    }

    private static void ShowOtherRoom(FakeActiveRoomContext context)
    {
        ConversationRoomItem opened = context.ActiveRoom!;
        context.Others[opened.RoomId] = opened;
        context.ActiveRoomId = Guid.CreateVersion7();
        context.ActiveRoom = opened with { RoomId = context.ActiveRoomId, Kind = ConversationKind.Direct };
    }
}
