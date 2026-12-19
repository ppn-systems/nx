// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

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
                () => this.CanManage,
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
        IsPinned = false,
        IsHidden = false,
    };

    [Fact]
    public async Task SetDisappearing_Ok_AppliesRoomAndRaisesDisappearingText()
    {
        Harness h = new();
        List<string?> raised = [];
        h.Vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await h.Vm.SetDisappearingCommand.ExecuteAsync(86400).ConfigureAwait(true);

        Assert.Equal(86400, h.Vm.DisappearingSeconds);
        Assert.Equal(h.Loc.Disappearing1DayOption, h.Vm.DisappearingText);
        Assert.Contains(nameof(RoomActionsViewModel.DisappearingText), raised);
        Assert.Equal(86400, Assert.Single(h.Applied).DisappearingSeconds);
    }

    [Fact]
    public async Task SetDisappearing_NegativeSeconds_DoesNothing()
    {
        Harness h = new();

        await h.Vm.SetDisappearingCommand.ExecuteAsync(-1).ConfigureAwait(true);

        _ = await h.Session.DidNotReceiveWithAnyArgs().UpdateRoomManagementAsync(default, default, default, default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task SetDisappearing_WhenSessionRejects_KeepsTheValue()
    {
        Harness h = new(OpStatus.Forbidden);

        await h.Vm.SetDisappearingCommand.ExecuteAsync(604800).ConfigureAwait(true);

        Assert.Equal(0, h.Vm.DisappearingSeconds);
        Assert.Empty(h.Applied);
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

        await h.Vm.ClearHistoryCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.Received(1).ClearRoomHistoryAsync(s_roomId, 42, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal([$"cleared:{s_roomId}"], h.Log);
    }

    [Fact]
    public async Task ClearHistory_WhenSessionRejects_DoesNotInvokeHistoryCleared()
    {
        Harness h = new(OpStatus.Forbidden);

        await h.Vm.ClearHistoryCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Empty(h.Log);
    }

    [Fact]
    public async Task Leave_DirectRoom_DoesNothing()
    {
        Harness h = new(kind: ConversationKind.Direct);

        await h.Vm.LeaveCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.DidNotReceiveWithAnyArgs().LeaveRoomAsync(default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Leave_Group_Ok_RemovesTheRoomFromTheList()
    {
        Harness h = new();

        await h.Vm.LeaveCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal([$"remove:{s_roomId}"], h.Log);
    }

    [Fact]
    public async Task Delete_WithoutManagePermission_DoesNothing()
    {
        Harness h = new() { CanManage = false };

        await h.Vm.DeleteCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.DidNotReceiveWithAnyArgs().DeleteRoomAsync(default, default).ConfigureAwait(true);
        Assert.Empty(h.Log);
    }

    [Fact]
    public async Task Delete_Manager_Ok_RemovesTheRoomFromTheList()
    {
        Harness h = new();

        await h.Vm.DeleteCommand.ExecuteAsync(null).ConfigureAwait(true);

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
