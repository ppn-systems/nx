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
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.Rooms.RoomSettings;
using Xunit;

namespace Nx.UI.Tests.Rooms.RoomSettings;

[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomDisappearingViewModelTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000d7a1");

    private sealed class Harness
    {
        public Harness(OpStatus status = OpStatus.Ok, int current = 604800)
        {
            this.Context.ActiveRoomId = s_roomId;
            this.Context.ActiveRoom = new ConversationRoomItem
            {
                RoomId = s_roomId,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "Team",
                DisappearingSeconds = current,
            };
            _ = this.Session.RoomManagement.UpdateRoomManagementAsync(
                    Arg.Any<Guid>(), Arg.Any<RoomMemberPermissions>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(status);
            this.Actions = new RoomActionsViewModel(
                this.Session,
                new LocalizationService(),
                new FakeTimeProvider(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero)),
                this.Context,
                this.Context.Find,
                () => true,
                () => false,
                () => false,
                this.Applied.Add,
                () => { },
                _ => { },
                _ => Task.CompletedTask);
        }

        public IWorkspaceSession Session { get; } = TestSessions.Substitute();

        public FakeActiveRoomContext Context { get; } = new();

        public List<ConversationRoomItem> Applied { get; } = [];

        public RoomActionsViewModel Actions { get; }

        public RoomDisappearingViewModel Vm => this.Actions.Disappearing;
    }

    [Fact]
    public void Open_PreselectsTheRoomsCurrentValue()
    {
        Harness h = new(current: 604800);

        h.Vm.OpenCommand.Execute(null);

        Assert.True(h.Vm.IsOpen);
        Assert.Equal(604800, h.Vm.SelectedSeconds);
        DisappearingOptionViewModel selected = Assert.Single(h.Vm.Options, o => o.IsSelected);
        Assert.Equal(604800, selected.Seconds);
    }

    [Fact]
    public void Options_AreExactlyTheServerSupportedValues()
        => Assert.Equal([0, 86400, 604800, 2592000], [.. new Harness().Vm.Options.Select(o => o.Seconds)]);

    [Fact]
    public async Task Cancel_SendsNothing()
    {
        Harness h = new(current: 0);
        h.Vm.OpenCommand.Execute(null);
        h.Vm.SelectCommand.Execute(86400);

        h.Vm.CloseCommand.Execute(null);

        Assert.False(h.Vm.IsOpen);
        _ = await h.Session.RoomManagement.DidNotReceiveWithAnyArgs().UpdateRoomManagementAsync(default, default, default, default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Confirm_SendsExactlyTheChosenValueOnce()
    {
        Harness h = new(current: 0);
        List<string?> raised = [];
        h.Actions.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        h.Vm.OpenCommand.Execute(null);
        h.Vm.SelectCommand.Execute(86400);

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.RoomManagement.Received(1).UpdateRoomManagementAsync(
            s_roomId, Arg.Any<RoomMemberPermissions>(), Arg.Any<bool>(), Arg.Any<bool>(), 86400, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(86400, Assert.Single(h.Applied).DisappearingSeconds);
        Assert.Equal(86400, h.Actions.DisappearingSeconds);
        Assert.False(h.Vm.IsOpen);
        Assert.Equal(new LocalizationService().Disappearing1DayOption, h.Actions.DisappearingText);
        Assert.Contains(nameof(RoomActionsViewModel.DisappearingText), raised);
    }

    [Fact]
    public async Task Confirm_UnchangedValue_SendsNothing()
    {
        Harness h = new(current: 604800);
        h.Vm.OpenCommand.Execute(null);

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.RoomManagement.DidNotReceiveWithAnyArgs().UpdateRoomManagementAsync(default, default, default, default, default, default).ConfigureAwait(true);
        Assert.Empty(h.Applied);
        Assert.False(h.Vm.IsOpen);
    }

    [Fact]
    public async Task Confirm_WhenSessionRejects_KeepsTheValue()
    {
        Harness h = new(OpStatus.Forbidden, current: 0);
        h.Vm.OpenCommand.Execute(null);
        h.Vm.SelectCommand.Execute(2592000);

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(0, h.Actions.DisappearingSeconds);
        Assert.Empty(h.Applied);
    }

    [Fact]
    public void Select_UnknownValue_IsIgnored()
    {
        Harness h = new(current: 86400);
        h.Vm.OpenCommand.Execute(null);

        h.Vm.SelectCommand.Execute(12345);

        Assert.Equal(86400, h.Vm.SelectedSeconds);
        Assert.Equal(86400, Assert.Single(h.Vm.Options, o => o.IsSelected).Seconds);
    }

    [Fact]
    public void Open_UnknownCurrentValue_FallsBackToNever()
    {
        Harness h = new(current: 999);

        h.Vm.OpenCommand.Execute(null);

        Assert.Equal(0, h.Vm.SelectedSeconds);
    }

    [Fact]
    public void Open_OnOmnichannelRoom_StaysClosed()
    {
        Harness h = new();
        h.Context.IsOmnichannelRoom = true;

        h.Vm.OpenCommand.Execute(null);

        Assert.False(h.Vm.IsOpen);
    }

    [Fact]
    public async Task Confirm_AfterAnotherRoomBecameActive_SetsTheOpenedRoom()
    {
        Harness h = new(current: 604800);
        h.Vm.OpenCommand.Execute(null);
        h.Vm.SelectCommand.Execute(86400);
        ConversationRoomItem opened = h.Context.ActiveRoom!;
        h.Context.Others[s_roomId] = opened;
        h.Context.ActiveRoomId = Guid.CreateVersion7();
        h.Context.ActiveRoom = opened with { RoomId = h.Context.ActiveRoomId, DisappearingSeconds = 0 };

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        _ = await h.Session.RoomManagement.Received(1).UpdateRoomManagementAsync(s_roomId, opened.MemberPermissions, opened.HighlightAdminMessages, opened.AllowNewMemberHistory, 86400, Arg.Any<CancellationToken>());
        ConversationRoomItem applied = Assert.Single(h.Applied);
        Assert.Equal(s_roomId, applied.RoomId);
        Assert.Equal(86400, applied.DisappearingSeconds);
    }

    [Fact]
    public async Task Confirm_OpenedRoomGoneFromTheList_SendsNothingAndShowsTheFailure()
    {
        Harness h = new(current: 604800);
        h.Vm.OpenCommand.Execute(null);
        h.Vm.SelectCommand.Execute(86400);
        h.Context.ActiveRoom = null;

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(h.Vm.IsOpen);
        Assert.True(h.Vm.SaveFailed);
        _ = await h.Session.RoomManagement.DidNotReceiveWithAnyArgs().UpdateRoomManagementAsync(default, default, default, default, default, default);
    }

    [Fact]
    public async Task Confirm_RoomLeftTheScreenWhileSaving_AppliesOnTheRoomAsItIsThen()
    {
        Harness h = new(current: 604800);
        TaskCompletionSource<OpStatus> answer = new();
        _ = h.Session.RoomManagement.UpdateRoomManagementAsync(
                Arg.Any<Guid>(), Arg.Any<RoomMemberPermissions>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(answer.Task);
        h.Vm.OpenCommand.Execute(null);
        h.Vm.SelectCommand.Execute(86400);
        ConversationRoomItem opened = h.Context.ActiveRoom!;

        Task saving = h.Vm.ConfirmCommand.ExecuteAsync(null);
        h.Context.Others[s_roomId] = opened with { Title = "renamed" };
        h.Context.ActiveRoomId = Guid.CreateVersion7();
        h.Context.ActiveRoom = opened with { RoomId = h.Context.ActiveRoomId };
        answer.SetResult(OpStatus.Ok);
        await saving.ConfigureAwait(true);

        Assert.Equal("renamed", Assert.Single(h.Applied).Title);
    }
}
