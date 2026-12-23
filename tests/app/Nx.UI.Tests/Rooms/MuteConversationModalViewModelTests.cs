// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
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
public sealed class MuteConversationModalViewModelTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000c001");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = Substitute.For<IWorkspaceSession>();

        public FakeTimeProvider Time { get; } = new(s_now);

        public FakeActiveRoomContext Context { get; } = new() { ActiveRoom = NewRoom(isMuted: false) };

        public ConversationRoomItem? Room
        {
            get => this.Context.ActiveRoom;
            set => this.Context.ActiveRoom = value;
        }

        public List<ConversationRoomItem> Applied { get; } = [];

        public MuteConversationModalViewModel Vm { get; }

        public Harness(OpStatus status = OpStatus.Ok)
        {
            _ = this.Session.SetRoomPreferenceAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(status);
            this.Vm = new MuteConversationModalViewModel(
                this.Session,
                new LocalizationService(),
                this.Time,
                this.Context,
                this.Context.Find,
                this.Applied.Add);
        }
    }

    private static ConversationRoomItem NewRoom(bool isMuted) => new()
    {
        RoomId = s_roomId,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PublicChannel,
        Title = "kenh",
        IsPinned = true,
        IsHidden = false,
        IsMuted = isMuted,
        MutedUntilUtc = isMuted ? s_now.AddHours(2) : null,
    };

    [Fact]
    public async Task OpenOrUnmute_WithoutActiveRoom_DoesNothing()
    {
        Harness h = new() { Room = null };

        await h.Vm.OpenOrUnmuteCommand.ExecuteAsync(null);

        Assert.False(h.Vm.IsOpen);
        Assert.Empty(h.Applied);
        _ = await h.Session.DidNotReceive().SetRoomPreferenceAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OpenOrUnmute_UnmutedRoom_ResetsIndexAndOpensWithoutSessionCall()
    {
        Harness h = new();
        h.Vm.SelectOptionCommand.Execute(3);

        await h.Vm.OpenOrUnmuteCommand.ExecuteAsync(null);

        Assert.Equal(0, h.Vm.SelectedOptionIndex);
        Assert.True(h.Vm.IsOpen);
        _ = await h.Session.DidNotReceive().SetRoomPreferenceAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OpenOrUnmute_MutedRoomOk_UnmutesAndReportsRoomWithoutMuteUntil()
    {
        Harness h = new() { Room = NewRoom(isMuted: true) };

        await h.Vm.OpenOrUnmuteCommand.ExecuteAsync(null);

        _ = await h.Session.Received(1).SetRoomPreferenceAsync(s_roomId, true, 0L, false, Arg.Any<CancellationToken>());
        ConversationRoomItem applied = Assert.Single(h.Applied);
        Assert.False(applied.IsMuted);
        Assert.Null(applied.MutedUntilUtc);
        Assert.False(h.Vm.IsOpen);
    }

    [Fact]
    public async Task OpenOrUnmute_MutedRoomFailure_AppliesNothing()
    {
        Harness h = new(OpStatus.Forbidden) { Room = NewRoom(isMuted: true) };

        await h.Vm.OpenOrUnmuteCommand.ExecuteAsync(null);

        Assert.Empty(h.Applied);
        Assert.False(h.Vm.IsOpen);
    }

    [Fact]
    public void SelectOption_StoresIndex()
    {
        Harness h = new();

        h.Vm.SelectOptionCommand.Execute(2);

        Assert.Equal(2, h.Vm.SelectedOptionIndex);
    }

    [Fact]
    public async Task Confirm_OneHour_SendsUnixMillisecondsAndAppliesMutedRoom()
    {
        Harness h = new();
        await h.Vm.OpenOrUnmuteCommand.ExecuteAsync(null);
        h.Vm.SelectOptionCommand.Execute(0);

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        _ = await h.Session.Received(1).SetRoomPreferenceAsync(
            s_roomId, true, s_now.AddHours(1).ToUnixTimeMilliseconds(), false, Arg.Any<CancellationToken>());
        ConversationRoomItem applied = Assert.Single(h.Applied);
        Assert.True(applied.IsMuted);
        Assert.Equal(s_now.AddHours(1), applied.MutedUntilUtc);
        Assert.False(h.Vm.IsOpen);
    }

    [Fact]
    public async Task Confirm_FourHours_SendsNowPlusFourHours()
    {
        Harness h = new();
        await h.Vm.OpenOrUnmuteCommand.ExecuteAsync(null);
        h.Vm.SelectOptionCommand.Execute(1);

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        _ = await h.Session.Received(1).SetRoomPreferenceAsync(
            s_roomId, true, s_now.AddHours(4).ToUnixTimeMilliseconds(), false, Arg.Any<CancellationToken>());
        Assert.Equal(s_now.AddHours(4), Assert.Single(h.Applied).MutedUntilUtc);
    }

    [Fact]
    public async Task Confirm_UntilOn_SendsMinusOneAndMaxValue()
    {
        Harness h = new();
        await h.Vm.OpenOrUnmuteCommand.ExecuteAsync(null);
        h.Vm.SelectOptionCommand.Execute(3);

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        _ = await h.Session.Received(1).SetRoomPreferenceAsync(s_roomId, true, -1L, false, Arg.Any<CancellationToken>());
        Assert.Equal(DateTimeOffset.MaxValue, Assert.Single(h.Applied).MutedUntilUtc);
    }

    [Fact]
    public async Task Confirm_NextEightAm_TargetsFutureLocalEightWithinOneDay()
    {
        // Time-zone independent: whatever TimeZoneInfo.Local is, the target is the next local 08:00.
        Harness h = new();
        await h.Vm.OpenOrUnmuteCommand.ExecuteAsync(null);
        h.Vm.SelectOptionCommand.Execute(2);

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        DateTimeOffset until = Assert.Single(h.Applied).MutedUntilUtc!.Value;
        Assert.True(until > s_now);
        Assert.True(until <= s_now.AddHours(24));
        Assert.Equal(8, until.ToLocalTime().Hour);
        Assert.Equal(0, until.ToLocalTime().Minute);
    }

    [Fact]
    public async Task Confirm_Failure_StaysOpenAndAppliesNothing()
    {
        Harness h = new(OpStatus.Forbidden);
        await h.Vm.OpenOrUnmuteCommand.ExecuteAsync(null);

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(h.Vm.IsOpen);
        Assert.Empty(h.Applied);
    }

    [Fact]
    public async Task OpenOrUnmute_ExpiredMute_OpensPicker()
    {
        Harness h = new() { Room = NewRoom(isMuted: true) with { MutedUntilUtc = s_now.AddMinutes(-1) } };

        await h.Vm.OpenOrUnmuteCommand.ExecuteAsync(null);

        Assert.True(h.Vm.IsOpen);
        Assert.Empty(h.Applied);
        _ = await h.Session.DidNotReceive().SetRoomPreferenceAsync(Arg.Any<Guid>(), Arg.Any<bool>(), 0L, Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Confirm_AfterAnotherRoomBecameActive_MutesTheOpenedRoom()
    {
        Harness h = new();
        await h.Vm.OpenOrUnmuteCommand.ExecuteAsync(null);
        ShowOtherRoom(h.Context);

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        _ = await h.Session.Received(1).SetRoomPreferenceAsync(s_roomId, true, Arg.Any<long>(), false, Arg.Any<CancellationToken>());
        Assert.Equal(s_roomId, Assert.Single(h.Applied).RoomId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MuteOrUnmute_RoomChangedWhileSaving_AppliesOnTheRoomAsItIsThen(bool unmute)
    {
        Harness h = new() { Room = NewRoom(unmute) };
        TaskCompletionSource<OpStatus> answer = new();
        _ = h.Session.SetRoomPreferenceAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(answer.Task);
        Task saving;
        if (unmute)
        {
            saving = h.Vm.OpenOrUnmuteCommand.ExecuteAsync(null);
        }
        else
        {
            await h.Vm.OpenOrUnmuteCommand.ExecuteAsync(null);
            saving = h.Vm.ConfirmCommand.ExecuteAsync(null);
        }

        h.Room = NewRoom(unmute) with { Title = "doi ten" };
        answer.SetResult(OpStatus.Ok);
        await saving.ConfigureAwait(true);

        ConversationRoomItem applied = Assert.Single(h.Applied);
        Assert.Equal("doi ten", applied.Title);
        Assert.Equal(!unmute, applied.IsMuted);
    }

    [Fact]
    public async Task Confirm_OpenedRoomGoneFromTheList_SendsNothingAndShowsTheFailure()
    {
        Harness h = new();
        await h.Vm.OpenOrUnmuteCommand.ExecuteAsync(null);
        h.Room = null;

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(h.Vm.IsOpen);
        Assert.True(h.Vm.SaveFailed);
        _ = await h.Session.DidNotReceiveWithAnyArgs().SetRoomPreferenceAsync(default, default, default, default);
    }

    [Fact]
    public async Task Confirm_FailedForARoomNoLongerShown_ShowsItInTheDialogOnly()
    {
        Harness h = new(OpStatus.Forbidden);
        await h.Vm.OpenOrUnmuteCommand.ExecuteAsync(null);
        ShowOtherRoom(h.Context);

        await h.Vm.ConfirmCommand.ExecuteAsync(null);
        Assert.True(h.Vm.SaveFailed);
        h.Vm.CloseCommand.Execute(null);

        Assert.False(h.Vm.SaveFailed);
    }

    private static void ShowOtherRoom(FakeActiveRoomContext context)
    {
        ConversationRoomItem opened = context.ActiveRoom!;
        context.Others[opened.RoomId] = opened;
        context.ActiveRoomId = Guid.CreateVersion7();
        context.ActiveRoom = opened with { RoomId = context.ActiveRoomId, IsPinned = false };
    }
}
