// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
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

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomManagementViewModelTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000d5a1");

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = Substitute.For<IWorkspaceSession>();

        public FakeActiveRoomContext Context { get; } = new();

        public bool CanManage { get; set; } = true;

        public List<ConversationRoomItem> Applied { get; } = [];

        /// <summary>Keeps a saved or pushed room where <see cref="FakeActiveRoomContext.Find"/> looks, as the host's cache does.</summary>
        public void Hold(ConversationRoomItem room)
        {
            if (this.Context.ActiveRoom?.RoomId == room.RoomId)
            {
                this.Context.ActiveRoom = room;
            }
            else
            {
                this.Context.Others[room.RoomId] = room;
            }
        }

        public TaskCompletionSource<OpStatus> HoldFirstCall()
        {
            TaskCompletionSource<OpStatus> first = new();
            _ = this.Session.UpdateRoomManagementAsync(
                    Arg.Any<Guid>(), Arg.Any<RoomMemberPermissions>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(_ => first.Task, _ => Task.FromResult(OpStatus.Ok));
            return first;
        }

        /// <summary>A change somebody else made reaches the client.</summary>
        public void Push(ConversationRoomItem room)
        {
            this.Hold(room);
            if (this.Context.ActiveRoom?.RoomId == room.RoomId)
            {
                this.Vm.Load(room);
            }
        }

        public RoomManagementViewModel Vm { get; }

        public Harness(OpStatus status = OpStatus.Ok, bool withRoom = true)
        {
            if (withRoom)
            {
                this.Context.ActiveRoomId = s_roomId;
                this.Context.ActiveRoom = NewRoom();
            }

            _ = this.Session.UpdateRoomManagementAsync(
                    Arg.Any<Guid>(), Arg.Any<RoomMemberPermissions>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(status);
            this.Vm = new RoomManagementViewModel(this.Session, this.Context, this.Context.Find, () => this.CanManage, room =>
            {
                this.Applied.Add(room);
                this.Hold(room);
            }, new LocalizationService());
        }
    }

    private static ConversationRoomItem NewRoom() => new()
    {
        RoomId = s_roomId,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PublicChannel,
        Title = "Team",
        MemberPermissions = RoomMemberPermissions.SendMessages,
        HighlightAdminMessages = false,
        AllowNewMemberHistory = false,
        DisappearingSeconds = 86400,
    };

    [Fact]
    public async Task Load_SetsTheSixSwitchesWithoutSaving()
    {
        Harness h = new();

        h.Vm.Load(NewRoom());

        Assert.False(h.Vm.AllowChangeGroupInfo);
        Assert.False(h.Vm.AllowPinMessages);
        Assert.False(h.Vm.AllowCreateNotes);
        Assert.True(h.Vm.AllowSendMessages);
        Assert.False(h.Vm.HighlightAdminMessages);
        Assert.False(h.Vm.AllowNewMemberHistory);
        _ = await h.Session.DidNotReceiveWithAnyArgs().UpdateRoomManagementAsync(default, default, default, default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Toggle_WhenManager_SavesMaskAndAppliesTheUpdatedRoom()
    {
        Harness h = new();
        h.Vm.Load(NewRoom());

        h.Vm.AllowPinMessages = true;

        _ = await h.Session.Received(1).UpdateRoomManagementAsync(
            s_roomId, RoomMemberPermissions.SendMessages | RoomMemberPermissions.PinMessagesAndNotes, false, false, 86400, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        ConversationRoomItem applied = Assert.Single(h.Applied);
        Assert.Equal(RoomMemberPermissions.SendMessages | RoomMemberPermissions.PinMessagesAndNotes, applied.MemberPermissions);
        Assert.False(applied.HighlightAdminMessages);
        Assert.False(applied.AllowNewMemberHistory);
    }

    [Theory]
    [InlineData(0, RoomMemberPermissions.ChangeNameAndAvatar)]
    [InlineData(1, RoomMemberPermissions.PinMessagesAndNotes)]
    [InlineData(2, RoomMemberPermissions.CreateNotesAndReminders)]
    [InlineData(3, RoomMemberPermissions.SendMessages)]
    public async Task Toggle_MapsEachSwitchToItsPermissionBit(int which, RoomMemberPermissions bit)
    {
        Harness h = new();
        h.Context.ActiveRoom = NewRoom() with { MemberPermissions = RoomMemberPermissions.None };
        h.Vm.Load(NewRoom() with { MemberPermissions = RoomMemberPermissions.None });

        switch (which)
        {
            case 0: h.Vm.AllowChangeGroupInfo = true; break;
            case 1: h.Vm.AllowPinMessages = true; break;
            case 2: h.Vm.AllowCreateNotes = true; break;
            default: h.Vm.AllowSendMessages = true; break;
        }

        _ = await h.Session.Received(1).UpdateRoomManagementAsync(
            s_roomId, bit, false, false, 86400, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Toggle_WhenNotManager_SendsNothing()
    {
        Harness h = new() { CanManage = false };
        h.Vm.Load(NewRoom());

        h.Vm.AllowPinMessages = true;

        _ = await h.Session.DidNotReceiveWithAnyArgs().UpdateRoomManagementAsync(default, default, default, default, default, default).ConfigureAwait(true);
        Assert.Empty(h.Applied);
    }

    [Fact]
    public async Task Toggle_WithoutActiveRoom_SendsNothing()
    {
        Harness h = new(withRoom: false);

        h.Vm.AllowPinMessages = true;

        _ = await h.Session.DidNotReceiveWithAnyArgs().UpdateRoomManagementAsync(default, default, default, default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Toggle_WhenSessionRejects_AppliesNothing()
    {
        Harness h = new(OpStatus.Forbidden);
        h.Vm.Load(NewRoom());

        h.Vm.AllowPinMessages = true;

        _ = await h.Session.Received(1).UpdateRoomManagementAsync(
            Arg.Any<Guid>(), Arg.Any<RoomMemberPermissions>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(h.Applied);
    }

    [Fact]
    public async Task Load_ResetsTheSuppressionSoTheNextToggleSaves()
    {
        Harness h = new();
        h.Vm.Load(NewRoom());
        h.Vm.Load(NewRoom());

        h.Vm.HighlightAdminMessages = true;

        _ = await h.Session.Received(1).UpdateRoomManagementAsync(
            Arg.Any<Guid>(), Arg.Any<RoomMemberPermissions>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Toggle_RoomLeftTheScreenWhileSaving_SendsAndKeepsWhatTheRoomHoldsNow()
    {
        Harness h = new();
        TaskCompletionSource<OpStatus> first = new();
        TaskCompletionSource<ConversationRoomItem> applied = new();
        _ = h.Session.UpdateRoomManagementAsync(
                Arg.Any<Guid>(), Arg.Any<RoomMemberPermissions>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(_ => first.Task, _ => Task.FromResult(OpStatus.Ok));
        RoomManagementViewModel vm = new(h.Session, h.Context, h.Context.Find, () => true, room =>
        {
            h.Hold(room);
            if (room.AllowNewMemberHistory && (room.MemberPermissions & RoomMemberPermissions.PinMessagesAndNotes) != 0)
            {
                _ = applied.TrySetResult(room);
            }
        }, new LocalizationService());
        vm.Load(NewRoom());

        vm.AllowPinMessages = true;
        vm.AllowNewMemberHistory = true;
        h.Context.Others[s_roomId] = NewRoom() with { Title = "Tên mới", DisappearingSeconds = 604800 };
        h.Context.ActiveRoomId = Guid.CreateVersion7();
        h.Context.ActiveRoom = NewRoom() with { RoomId = h.Context.ActiveRoomId };
        first.SetResult(OpStatus.Ok);
        ConversationRoomItem saved = await applied.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(s_roomId, saved.RoomId);
        Assert.Equal("Tên mới", saved.Title);
        Assert.Equal(604800, saved.DisappearingSeconds);
        _ = await h.Session.Received(1).UpdateRoomManagementAsync(
            s_roomId, RoomMemberPermissions.SendMessages | RoomMemberPermissions.PinMessagesAndNotes, false, true, 604800, Arg.Any<CancellationToken>());
    }

    // Lets the continuations queued on the test's single thread run.
    private static async Task SettleAsync()
    {
        for (int i = 0; i < 10; i++)
        {
            await Task.Yield();
        }
    }

    private static Task<OpStatus> Sent(Harness h, int calls, RoomMemberPermissions permissions, bool highlight, bool history)
        => h.Session.Received(calls).UpdateRoomManagementAsync(
            s_roomId, permissions, highlight, history, 86400, Arg.Any<CancellationToken>());

    private static void AssertCalls(Harness h, int expected)
        => Assert.Equal(expected, h.Session.ReceivedCalls().Count());

    [SingleThreadFact]
    public async Task Save_SomebodyElseChangedAnotherSwitch_TheNextCallAndTheScreenKeepIt()
    {
        Harness h = new();
        TaskCompletionSource<OpStatus> first = h.HoldFirstCall();
        h.Vm.Load(NewRoom());

        h.Vm.AllowPinMessages = true;
        h.Push(NewRoom() with { MemberPermissions = RoomMemberPermissions.SendMessages | RoomMemberPermissions.CreateNotesAndReminders });
        Assert.True(h.Vm.AllowPinMessages);
        Assert.True(h.Vm.AllowCreateNotes);
        h.Vm.AllowNewMemberHistory = true;
        first.SetResult(OpStatus.Ok);
        await SettleAsync().ConfigureAwait(true);

        RoomMemberPermissions all = RoomMemberPermissions.SendMessages | RoomMemberPermissions.PinMessagesAndNotes | RoomMemberPermissions.CreateNotesAndReminders;
        _ = await Sent(h, 1, all, false, true).ConfigureAwait(true);
        AssertCalls(h, 2);
        Assert.Equal(all, h.Applied[^1].MemberPermissions);
        Assert.True(h.Applied[^1].AllowNewMemberHistory);
        Assert.True(h.Vm.AllowPinMessages);
        Assert.True(h.Vm.AllowCreateNotes);
        Assert.True(h.Vm.AllowNewMemberHistory);
        Assert.False(h.Vm.SaveFailed);
    }

    [SingleThreadFact]
    public async Task Save_Refused_ShowsWhatSomebodyElseSetAndNotTheRefusedSwitch()
    {
        Harness h = new();
        TaskCompletionSource<OpStatus> first = h.HoldFirstCall();
        h.Vm.Load(NewRoom());

        h.Vm.AllowPinMessages = true;
        h.Push(NewRoom() with { HighlightAdminMessages = true });
        first.SetResult(OpStatus.Forbidden);
        await SettleAsync().ConfigureAwait(true);

        AssertCalls(h, 1);
        Assert.Empty(h.Applied);
        Assert.True(h.Vm.HighlightAdminMessages);
        Assert.False(h.Vm.AllowPinMessages);
        Assert.True(h.Vm.SaveFailed);
    }

    [SingleThreadFact]
    public async Task Save_RefusedAfterASwitchWasPressedAndPressedBack_IsNotSentAgain()
    {
        Harness h = new();
        TaskCompletionSource<OpStatus> first = h.HoldFirstCall();
        h.Vm.Load(NewRoom());

        h.Vm.AllowPinMessages = true;
        h.Vm.AllowNewMemberHistory = true;
        h.Vm.AllowNewMemberHistory = false;
        first.SetResult(OpStatus.Forbidden);
        await SettleAsync().ConfigureAwait(true);

        AssertCalls(h, 1);
        Assert.True(h.Vm.SaveFailed);
        Assert.False(h.Vm.AllowPinMessages);
        Assert.False(h.Vm.AllowNewMemberHistory);
    }

    [SingleThreadFact]
    public async Task Save_SwitchPressedBackWhileInFlight_LeavesTheSavedValue()
    {
        Harness h = new();
        TaskCompletionSource<OpStatus> first = h.HoldFirstCall();
        h.Vm.Load(NewRoom());

        h.Vm.AllowPinMessages = true;
        h.Vm.AllowPinMessages = false;
        first.SetResult(OpStatus.Ok);
        await SettleAsync().ConfigureAwait(true);

        _ = await Sent(h, 1, RoomMemberPermissions.SendMessages, false, false).ConfigureAwait(true);
        AssertCalls(h, 2);
        Assert.Equal(RoomMemberPermissions.SendMessages, h.Applied[^1].MemberPermissions);
        Assert.False(h.Vm.AllowPinMessages);
    }

    [SingleThreadFact]
    public async Task Save_SwitchPressedTwiceMoreWhileInFlight_SendsItOnce()
    {
        Harness h = new();
        TaskCompletionSource<OpStatus> first = h.HoldFirstCall();
        h.Vm.Load(NewRoom());

        h.Vm.AllowNewMemberHistory = true;
        h.Vm.AllowNewMemberHistory = false;
        h.Vm.AllowNewMemberHistory = true;
        first.SetResult(OpStatus.Ok);
        await SettleAsync().ConfigureAwait(true);

        AssertCalls(h, 1);
        Assert.True(h.Vm.AllowNewMemberHistory);
    }

    [SingleThreadFact]
    public async Task Save_SameSwitchChangedByBoth_SendsThisUsersWish()
    {
        Harness h = new();
        TaskCompletionSource<OpStatus> first = h.HoldFirstCall();
        h.Vm.Load(NewRoom());

        h.Vm.AllowNewMemberHistory = true;
        h.Vm.AllowNewMemberHistory = false;
        h.Push(NewRoom() with { AllowNewMemberHistory = true });
        Assert.False(h.Vm.AllowNewMemberHistory);
        first.SetResult(OpStatus.Ok);
        await SettleAsync().ConfigureAwait(true);

        _ = await Sent(h, 1, RoomMemberPermissions.SendMessages, false, false).ConfigureAwait(true);
        AssertCalls(h, 2);
        Assert.False(h.Applied[^1].AllowNewMemberHistory);
        Assert.False(h.Vm.AllowNewMemberHistory);
    }

    [SingleThreadFact]
    public async Task Save_RoomLeftTheScreen_KeepsWhatSomebodyElseSetOnIt()
    {
        Harness h = new();
        TaskCompletionSource<OpStatus> first = h.HoldFirstCall();
        h.Vm.Load(NewRoom());

        h.Vm.AllowPinMessages = true;
        h.Vm.AllowNewMemberHistory = true;
        h.Context.ActiveRoomId = Guid.CreateVersion7();
        h.Context.ActiveRoom = NewRoom() with { RoomId = h.Context.ActiveRoomId };
        h.Vm.Load(h.Context.ActiveRoom);
        h.Push(NewRoom() with { HighlightAdminMessages = true });
        first.SetResult(OpStatus.Ok);
        await SettleAsync().ConfigureAwait(true);

        RoomMemberPermissions permissions = RoomMemberPermissions.SendMessages | RoomMemberPermissions.PinMessagesAndNotes;
        _ = await Sent(h, 1, permissions, true, true).ConfigureAwait(true);
        AssertCalls(h, 2);
        Assert.Equal(s_roomId, h.Applied[^1].RoomId);
        Assert.True(h.Applied[^1].HighlightAdminMessages);
        Assert.False(h.Vm.HighlightAdminMessages);
        Assert.False(h.Vm.AllowPinMessages);
    }
}
