// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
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

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomActionsViewModelTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000d6a1");

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = Substitute.For<IWorkspaceSession>();

        public FakeActiveRoomContext Context { get; } = new();

        public LocalizationService Loc { get; } = new();

        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));

        public bool CanManage { get; set; } = true;

        public bool OtherOwnerKnown { get; set; }

        public List<string> Log { get; } = [];

        public List<ConversationRoomItem> Applied { get; } = [];

        public RoomActionsViewModel Vm { get; }

        public Harness(OpStatus status = OpStatus.Ok, ConversationKind kind = ConversationKind.PublicChannel)
        {
            this.Context.ActiveRoomId = s_roomId;
            this.Context.ActiveRoom = NewRoom(kind);
            _ = this.Session.UpdateRoomManagementAsync(
                    Arg.Any<Guid>(), Arg.Any<RoomMemberPermissions>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(status);
            _ = this.Session.SetRoomPreferenceAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(status);
            _ = this.Session.ClearRoomHistoryAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(status);
            _ = this.Session.LeaveRoomAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(status);
            _ = this.Session.DeleteRoomAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(status);
            this.Vm = new RoomActionsViewModel(
                this.Session,
                this.Loc,
                this.Time,
                this.Context,
                this.Context.Find,
                () => this.CanManage,
                () => false,
                () => this.OtherOwnerKnown,
                room =>
                {
                    this.Applied.Add(room);
                    this.Log.Add("apply");
                },
                () => this.Log.Add("refresh"),
                room => this.Log.Add("cleared:" + room.RoomId),
                roomId =>
                {
                    this.Log.Add("remove:" + roomId);
                    return Task.CompletedTask;
                });
        }
    }

    private static ConversationRoomItem NewRoom(ConversationKind kind) => new()
    {
        RoomId = s_roomId,
        Section = WorkspaceSection.InternalChat,
        Kind = kind,
        Title = "Team",
        LastSeq = 42,
        MyRole = RoomMemberRole.Owner,
        IsPinned = false,
        IsHidden = false,
    };

    [Fact]
    public async Task DisappearingConfirm_Ok_AppliesRoomAndRaisesDisappearingText()
    {
        Harness h = new();
        List<string?> raised = [];
        h.Vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        h.Vm.Disappearing.OpenCommand.Execute(null);
        h.Vm.Disappearing.SelectCommand.Execute(86400);
        await h.Vm.Disappearing.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(86400, h.Vm.DisappearingSeconds);
        Assert.Equal(h.Loc.Disappearing1DayOption, h.Vm.DisappearingText);
        Assert.Contains(nameof(RoomActionsViewModel.DisappearingText), raised);
        Assert.Equal(86400, Assert.Single(h.Applied).DisappearingSeconds);
    }

    [Fact]
    public async Task TogglePin_Ok_FlipsFlagAppliesRoomAndRefreshesTheList()
    {
        Harness h = new();

        await h.Vm.TogglePinCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.Received(1).SetRoomPreferenceAsync(s_roomId, true, Arg.Any<long>(), false, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.True(h.Vm.IsPinned);
        Assert.True(Assert.Single(h.Applied).IsPinned);
        Assert.Equal(["apply", "refresh"], h.Log);
    }

    [Fact]
    public async Task TogglePin_WhenSessionRejects_ChangesNothing()
    {
        Harness h = new(OpStatus.Forbidden);

        await h.Vm.TogglePinCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(h.Vm.IsPinned);
        Assert.Empty(h.Log);
    }

    [Fact]
    public async Task ToggleHide_Ok_FlipsFlagAppliesRoomAndRefreshesTheList()
    {
        Harness h = new();

        await h.Vm.ToggleHideCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.Received(1).SetRoomPreferenceAsync(s_roomId, false, Arg.Any<long>(), true, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.True(h.Vm.IsHidden);
        Assert.Equal(["apply", "refresh"], h.Log);
    }

    [Fact]
    public async Task ClearHistory_Ok_SendsLastSeqAndInvokesHistoryCleared()
    {
        Harness h = new();

        await h.Vm.ClearHistoryCommand.ThenConfirmAsync(h.Vm.Confirmation).ConfigureAwait(true);

        _ = await h.Session.Received(1).ClearRoomHistoryAsync(s_roomId, 42, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal([$"cleared:{s_roomId}"], h.Log);
    }

    [Fact]
    public async Task ClearHistory_WhenSessionRejects_DoesNotInvokeHistoryCleared()
    {
        Harness h = new(OpStatus.Forbidden);

        await h.Vm.ClearHistoryCommand.ThenConfirmAsync(h.Vm.Confirmation).ConfigureAwait(true);

        Assert.Empty(h.Log);
    }

    [Fact]
    public async Task Leave_DirectRoom_DoesNothing()
    {
        Harness h = new(kind: ConversationKind.Direct);

        h.Vm.LeaveCommand.Execute(null);

        Assert.False(h.Vm.Confirmation.IsOpen);
        _ = await h.Session.DidNotReceiveWithAnyArgs().LeaveRoomAsync(default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Leave_Group_Ok_RemovesTheRoomFromTheList()
    {
        Harness h = new();

        await h.Vm.LeaveCommand.ThenConfirmAsync(h.Vm.Confirmation).ConfigureAwait(true);

        Assert.Equal([$"remove:{s_roomId}"], h.Log);
    }

    [Fact]
    public async Task Delete_WithoutManagePermission_DoesNothing()
    {
        Harness h = new();
        h.Context.ActiveRoom = NewRoom(ConversationKind.PublicChannel) with { MyRole = RoomMemberRole.Member };

        h.Vm.DeleteCommand.Execute(null);

        Assert.False(h.Vm.Confirmation.IsOpen);

        _ = await h.Session.DidNotReceiveWithAnyArgs().DeleteRoomAsync(default, default).ConfigureAwait(true);
        Assert.Empty(h.Log);
    }

    [Fact]
    public async Task Delete_Manager_Ok_RemovesTheRoomFromTheList()
    {
        Harness h = new();

        await h.Vm.DeleteCommand.ThenConfirmAsync(h.Vm.Confirmation).ConfigureAwait(true);

        _ = await h.Session.Received(1).DeleteRoomAsync(s_roomId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal([$"remove:{s_roomId}"], h.Log);
    }

    [Fact]
    public async Task TogglePin_ExpiredMute_SendsZeroMutedUntil()
    {
        Harness h = new();
        h.Context.ActiveRoom = NewRoom(ConversationKind.PublicChannel) with { IsMuted = true, MutedUntilUtc = h.Time.GetUtcNow().AddMinutes(-5) };

        await h.Vm.TogglePinCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.Received(1).SetRoomPreferenceAsync(s_roomId, true, 0L, false, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ToggleHide_ActiveMute_SendsTheStoredTimestamp()
    {
        Harness h = new();
        DateTimeOffset until = h.Time.GetUtcNow().AddHours(1);
        h.Context.ActiveRoom = NewRoom(ConversationKind.PublicChannel) with { IsMuted = true, MutedUntilUtc = until };

        await h.Vm.ToggleHideCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.Received(1).SetRoomPreferenceAsync(s_roomId, false, until.ToUnixTimeMilliseconds(), true, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }
}
