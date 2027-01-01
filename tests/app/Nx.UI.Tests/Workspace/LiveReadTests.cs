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
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Workspace.Notifications;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Workspace;

/// <summary>A message that arrives in the room on screen is reported as read, at most once per interval.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class LiveReadTests
{
    private static readonly Guid s_room = NotifyLevelWorkspaceHarness.ActiveRoom;
    private static readonly Guid s_other = NotifyLevelWorkspaceHarness.OtherRoom;
    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(6);

    public enum Quiet
    {
        Own,
        System,
        OlderEdit,
        ScrolledUp,
        CompactList,
        Oversee,
        NothingAtAll,
    }

    [Fact]
    public async Task APushIntoTheSeenRoom_IsReportedOnce()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Push(Incoming(s_room, 2));

            Assert.Equal([(s_room, 2L)], Marks(h));
            Assert.Equal(0, Row(h, s_room).UnreadCount);
        }
    }

    [Fact]
    public async Task TenPushesWithinTheInterval_GiveOneCallAtOnceAndOneAtItsEnd()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            for (long seq = 2; seq <= 11; seq++)
            {
                h.Push(Incoming(s_room, seq));
            }

            h.Time.Advance(s_interval - TimeSpan.FromMilliseconds(1));
            Assert.Equal([(s_room, 2L)], Marks(h));

            h.Time.Advance(TimeSpan.FromMilliseconds(1));

            Assert.Equal([(s_room, 2L), (s_room, 11L)], Marks(h));

            h.Time.Advance(s_interval);
            Assert.Equal(2, Marks(h).Count);
        }
    }

    [Theory]
    [InlineData(Quiet.Own)]
    [InlineData(Quiet.System)]
    [InlineData(Quiet.OlderEdit)]
    [InlineData(Quiet.ScrolledUp)]
    [InlineData(Quiet.CompactList)]
    [InlineData(Quiet.Oversee)]
    [InlineData(Quiet.NothingAtAll)]
    public async Task NothingNewThatWasSeen_CausesNoCall(Quiet quiet)
    {
        NotifyLevelWorkspaceHarness h = new(
        [
            Room(s_room) with { IsOverseeReadOnly = quiet == Quiet.Oversee },
            Room(s_other),
        ]);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            if (quiet == Quiet.Oversee)
            {
                // An overseen room stands after the member's own, so it is not the one opened at the start.
                await h.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
            }

            Assert.Equal(s_room, h.Vm.Room.ActiveRoomId);
            ChatMessageItem message = Incoming(s_room, 2);
            switch (quiet)
            {
                case Quiet.Own:
                    h.Push(message with { IsMine = true });
                    break;
                case Quiet.System:
                    h.Push(message with { IsSystem = true });
                    break;
                case Quiet.OlderEdit:
                    h.Push(Incoming(s_room, 1) with { ModSeq = 5 });
                    break;
                case Quiet.ScrolledUp:
                    h.Vm.MessageTimeline.UpdateScrollAtBottom(false);
                    h.Push(message);
                    break;
                case Quiet.CompactList:
                    h.Vm.SetCompactLayout(true);
                    h.Vm.BackToConversationListCommand.Execute(null);
                    h.Push(message);
                    break;
                case Quiet.Oversee:
                    h.Push(message);
                    break;
                case Quiet.NothingAtAll:
                default:
                    await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
                    break;
            }

            h.Time.Advance(s_interval);

            Assert.Empty(Marks(h));
        }
    }

    [Fact]
    public async Task APushIntoARoomThatStillLoads_OwesNothing()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        TaskCompletionSource<IReadOnlyList<ChatMessageItem>> load = new();
        _ = h.Session.LoadMessagesAsync(s_other, Arg.Any<CancellationToken>()).Returns(load.Task);
        await using (h.Vm.ConfigureAwait(true))
        {
            Task opening = h.Vm.SelectRoomAsync(s_other);

            h.Push(Incoming(s_other, 2));
            h.Vm.Navigation.IsInView = false;
            h.Time.Advance(s_interval);

            Assert.Empty(Marks(h));

            load.SetResult([]);
            await opening.ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AMessageAfterTheRoomWasLeft_IsNotCoveredByTheRequestThatWaits()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Push(Incoming(s_room, 2));
            h.Push(Incoming(s_room, 3));
            await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
            h.Push(Incoming(s_room, 4));

            h.Time.Advance(s_interval);

            Assert.Equal([(s_room, 2L), (s_room, 3L)], Marks(h));
            Assert.Equal(1, Row(h, s_room).UnreadCount);
        }
    }

    [Fact]
    public async Task AMentionAfterTheRoomWasLeft_StillCountsAfterTheReply()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Push(Incoming(s_room, 2));
            h.Push(Incoming(s_room, 3));
            await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
            h.Push(Incoming(s_room, 4) with { MentionsMe = true });

            h.Time.Advance(s_interval);

            Assert.Equal((1, 1), (Row(h, s_room).MentionCount, Row(h, s_room).UnreadCount));
        }
    }

    [Fact]
    public async Task AReplyBelowTheHead_LeavesWhatArrivedUnseenAboveIt()
    {
        NotifyLevelWorkspaceHarness h = new([Room(s_room), Room(s_other) with { LastSeq = 5, UnreadCount = 3 }]);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            _ = h.Session.LoadMessagesAsync(s_other, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Incoming(s_other, 3), Incoming(s_other, 4), Incoming(s_other, 5)]));
            TaskCompletionSource<OpStatus> reply = new();
            _ = h.Session.MarkReadAsync(s_other, 5, Arg.Any<CancellationToken>()).Returns(reply.Task);
            Task opening = h.Vm.SelectRoomAsync(s_other);
            await h.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
            h.Push(Incoming(s_other, 6));
            Assert.Equal(4, Row(h, s_other).UnreadCount);

            reply.SetResult(OpStatus.Ok);
            await opening.ConfigureAwait(true);

            Assert.Equal(1, Row(h, s_other).UnreadCount);
        }
    }

    [Fact]
    public async Task AFailedCall_GoesAgainWithTheNextSeenMessage_NotByTimeAlone()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Answer(h, OpStatus.Unavailable);
            h.Push(Incoming(s_room, 2));
            h.Time.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal([(s_room, 2L)], Marks(h));

            Answer(h, OpStatus.Ok);
            h.Push(Incoming(s_room, 3));

            Assert.Equal([(s_room, 2L), (s_room, 3L)], Marks(h));
        }
    }

    [Fact]
    public async Task AFailedCall_GoesAgainOnceTheIntervalHasPassed_WhenTheNextMessageComesBeforeIt()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Answer(h, OpStatus.Unavailable);
            h.Push(Incoming(s_room, 2));
            h.Time.Advance(TimeSpan.FromSeconds(1));
            h.Push(Incoming(s_room, 3));
            _ = Assert.Single(Marks(h));

            h.Time.Advance(s_interval);

            Assert.Equal([(s_room, 2L), (s_room, 3L)], Marks(h));
        }
    }

    [Fact]
    public async Task AFailedCall_GoesAgainWithTheReloadAfterAReconnect()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        NotifyLevelWorkspaceHarness h = await StartAsync(session).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Answer(h, OpStatus.Unavailable);
            h.Push(Incoming(s_room, 2));
            h.Time.Advance(s_interval);
            _ = Assert.Single(Marks(h));
            Answer(h, OpStatus.Ok);

            ((ISessionConnectionWorkspaceSession)h.Session).ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);

            Assert.Equal([(s_room, 2L), (s_room, 2L)], Marks(h));
        }
    }

    [Fact]
    public async Task LeavingTheView_SendsWhatWaitsAtOnce()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Push(Incoming(s_room, 2));
            h.Push(Incoming(s_room, 3));

            h.Vm.Navigation.IsInView = false;

            Assert.Equal([(s_room, 2L), (s_room, 3L)], Marks(h));
            h.Time.Advance(s_interval);
            Assert.Equal(2, Marks(h).Count);
        }
    }

    [Fact]
    public async Task ARoomTheServerReportsReadThatFar_OwesNothing()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Push(Incoming(s_room, 2));
            h.Push(Incoming(s_room, 3));

            h.Session.RoomReadStateUpdated += Raise.Event<Action<Guid, long, int>>(s_room, 3L, 0);
            h.Time.Advance(s_interval);

            Assert.Equal([(s_room, 2L)], Marks(h));
        }
    }

    [Fact]
    public async Task AFailedCall_GoesAgainWhenTheMemberOpensAnotherRoom()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Answer(h, OpStatus.Unavailable);
            h.Push(Incoming(s_room, 2));
            h.Time.Advance(s_interval);
            Answer(h, OpStatus.Ok);

            await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);

            Assert.Equal([(s_room, 2L), (s_room, 2L)], Marks(h));
        }
    }

    [Fact]
    public async Task ARequestThatIsOut_IsNotRepeatedByTimeAloneWhenItFails()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            TaskCompletionSource<OpStatus> reply = new();
            _ = h.Session.MarkReadAsync(s_room, 2, Arg.Any<CancellationToken>()).Returns(reply.Task);
            h.Push(Incoming(s_room, 2));
            await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);

            reply.SetResult(OpStatus.Unavailable);
            h.Time.Advance(s_interval);

            Assert.Equal([(s_room, 2L)], Marks(h));
        }
    }

    [Fact]
    public async Task APositionTheServerAnswersDuringTheWait_DoesNotHoldTheRoomBack()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Push(Incoming(s_room, 2));
            h.Push(Incoming(s_room, 3));
            h.Session.RoomReadStateUpdated += Raise.Event<Action<Guid, long, int>>(s_room, 3L, 0);
            h.Time.Advance(s_interval);

            h.Push(Incoming(s_room, 4));

            Assert.Equal([(s_room, 2L), (s_room, 4L)], Marks(h));
        }
    }

    [Fact]
    public async Task Disposing_StopsTheWait()
    {
        TimerWatch time = new();
        NotifyLevelWorkspaceHarness h = new([Room(s_room), Room(s_other)], time: time);
        await h.Vm.InitializeAsync().ConfigureAwait(true);
        h.Push(Incoming(s_room, 2));
        h.Push(Incoming(s_room, 3));
        Assert.Equal(1, time.Waiting(s_interval));

        await h.Vm.DisposeAsync().ConfigureAwait(true);

        Assert.Equal(0, time.Waiting(s_interval));
    }

    [Theory]
    [InlineData(false, 11)]
    [InlineData(true, 10)]
    public async Task AReplyAboveWhichTheRowsAreNotHeld_KeepsTheRowsCount(bool own, int expected)
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        NotifyLevelWorkspaceHarness h = await StartAsync(session).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
            Answer(h, OpStatus.Unavailable);
            h.Push(Incoming(s_other, 2));
            await h.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
            ListReports(h, Room(s_room), Room(s_other) with { LastSeq = 12, LastReadSeq = 1, UnreadCount = 10 });
            Reconnect(h);
            h.Push(Incoming(s_other, 13) with { IsMine = own });
            Answer(h, OpStatus.Ok);

            h.Time.Advance(s_interval);

            Assert.Equal((s_other, 2L), Marks(h)[^1]);
            Assert.Equal(expected, Row(h, s_other).UnreadCount);
        }
    }

    [Fact]
    public async Task AReplyBelowAGapWiderThanAPageInTheOpenRoom_KeepsTheRowsCount()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        NotifyLevelWorkspaceHarness h = await StartAsync(session).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            TaskCompletionSource<OpStatus> reply = new();
            _ = h.Session.MarkReadAsync(s_room, 2, Arg.Any<CancellationToken>()).Returns(reply.Task);
            h.Push(Incoming(s_room, 2));
            h.Vm.MessageTimeline.UpdateScrollAtBottom(false);
            ListReports(h, Room(s_room) with { LastSeq = 80, LastReadSeq = 1, UnreadCount = 78 }, Room(s_other));
            LoadBrings(h, s_room, Task.FromResult(Rows(31, 80)));
            Reconnect(h);

            reply.SetResult(OpStatus.Ok);
            await Task.Yield();

            Assert.Equal(78, Row(h, s_room).UnreadCount);
        }
    }

    [Fact]
    public async Task AMessageShownByTheFirstLoad_IsOwedWhenTheLoadEnds()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        TaskCompletionSource<IReadOnlyList<ChatMessageItem>> load = new();
        LoadBrings(h, s_other, load.Task);
        await using (h.Vm.ConfigureAwait(true))
        {
            Task opening = h.Vm.SelectRoomAsync(s_other);
            h.Push(Incoming(s_other, 2));
            Assert.Empty(Marks(h));

            load.SetResult(Rows(1, 2));
            await opening.ConfigureAwait(true);

            Assert.Equal([(s_other, 2L)], Marks(h));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APushWhileTheOpenRoomReloads_IsOwedOnlyWhenTheReloadBringsTheRows(bool fails)
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        NotifyLevelWorkspaceHarness h = await StartWithARowAsync(session).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            TaskCompletionSource<IReadOnlyList<ChatMessageItem>> load = new();
            LoadBrings(h, s_room, load.Task);
            _ = h.Session.LastMessageLoadFailed(s_room).Returns(fails);
            Reconnect(h);
            h.Push(Incoming(s_room, 20));
            Assert.Empty(Marks(h));

            load.SetResult(fails ? [] : Rows(1, 20));
            await Task.Yield();
            h.Push(Incoming(s_room, 21));
            h.Time.Advance(s_interval);

            Assert.Equal(fails ? [] : [(s_room, 20L), (s_room, 21L)], Marks(h));
        }
    }

    [Fact]
    public async Task AReloadAfterAFailedOne_OwesWhatItBrought()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        NotifyLevelWorkspaceHarness h = await StartWithARowAsync(session).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            LoadBrings(h, s_room, Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
            _ = h.Session.LastMessageLoadFailed(s_room).Returns(true);
            Reconnect(h);
            h.Push(Incoming(s_room, 20));
            Assert.Empty(Marks(h));

            LoadBrings(h, s_room, Task.FromResult(Rows(1, 20)));
            _ = h.Session.LastMessageLoadFailed(s_room).Returns(false);
            Reconnect(h);

            Assert.Equal([(s_room, 20L)], Marks(h));
        }
    }

    [Fact]
    public async Task APushThatTheReloadedRowsDoNotReach_IsNotOwed()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        NotifyLevelWorkspaceHarness h = await StartWithARowAsync(session).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            TaskCompletionSource<IReadOnlyList<ChatMessageItem>> load = new();
            LoadBrings(h, s_room, load.Task);
            Reconnect(h);
            h.Push(Incoming(s_room, 20));

            load.SetResult(Rows(1, 3));
            await Task.Yield();

            Assert.Empty(Marks(h));
        }
    }

    [Fact]
    public async Task ComingIntoViewWhileTheOpenRoomReloads_OwesNothingFromTheList()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        NotifyLevelWorkspaceHarness h = await StartWithARowAsync(session).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.Navigation.IsInView = false;
            TaskCompletionSource<IReadOnlyList<ChatMessageItem>> load = new();
            LoadBrings(h, s_room, load.Task);
            ListReports(h, Room(s_room) with { LastSeq = 9, LastReadSeq = 1, UnreadCount = 8 }, Room(s_other));
            Reconnect(h);

            h.Vm.Navigation.IsInView = true;
            Assert.Empty(Marks(h));

            load.SetResult(Rows(1, 9));
            await Task.Yield();

            Assert.Equal([(s_room, 9L)], Marks(h));
        }
    }

    [Fact]
    public async Task ALoadThatBringsNothingIntoAnEmptyRoom_ReportsNothingUntilOneSucceeds()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        NotifyLevelWorkspaceHarness h = new([Room(s_room), Room(s_other) with { LastSeq = 5, UnreadCount = 5 }], session: session);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            _ = h.Session.LastMessageLoadFailed(s_other).Returns(true);
            Answer(h, OpStatus.Unavailable);
            await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
            Answer(h, OpStatus.Ok);
            h.Time.Advance(s_interval);
            await h.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);

            Assert.Empty(Marks(h));
            Assert.Equal(5, Row(h, s_other).UnreadCount);

            await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
            _ = h.Session.LastMessageLoadFailed(s_other).Returns(false);
            LoadBrings(h, s_other, Task.FromResult(Rows(1, 5)));
            Reconnect(h);

            Assert.Equal([(s_other, 5L)], Marks(h));
        }
    }

    [Theory]
    [InlineData(OpStatus.NotFound)]
    [InlineData(OpStatus.Forbidden)]
    public async Task APositionRefusedForGood_IsNotSentAgain_WhateverHappens(OpStatus refusal)
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        NotifyLevelWorkspaceHarness h = await StartAsync(session).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Answer(h, refusal);
            h.Push(Incoming(s_room, 2));
            Answer(h, OpStatus.Ok);

            h.Time.Advance(s_interval);
            h.Vm.Navigation.IsInView = false;
            h.Vm.Navigation.IsInView = true;
            await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
            h.Time.Advance(s_interval);
            // A reload after a reconnect that still lists the room, and the room opened again.
            ListReports(h, Room(s_room) with { LastSeq = 2, LastReadSeq = 1, UnreadCount = 1 }, Room(s_other));
            LoadBrings(h, s_room, Task.FromResult(Rows(1, 2)));
            Reconnect(h);
            await h.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
            h.Time.Advance(s_interval);
            h.Vm.Navigation.IsInView = false;

            Assert.Equal([(s_room, 2L)], Marks(h));
        }
    }

    [Theory]
    [InlineData(OpStatus.Unavailable)]
    [InlineData(OpStatus.RateLimited)]
    [InlineData(OpStatus.Unauthorized)]
    [InlineData(OpStatus.Fault)]
    public async Task APositionRefusedForNow_IsStillSentWhenTheAppLeavesTheFront(OpStatus refusal)
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Answer(h, refusal);
            h.Push(Incoming(s_room, 2));
            h.Time.Advance(s_interval);
            Answer(h, OpStatus.Ok);

            h.Vm.Navigation.IsInView = false;

            Assert.Equal([(s_room, 2L), (s_room, 2L)], Marks(h));
        }
    }

    [Fact]
    public async Task ARefusal_EndsOnlyWhatWasSent()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            TaskCompletionSource<OpStatus> reply = new();
            _ = h.Session.MarkReadAsync(s_room, 2, Arg.Any<CancellationToken>()).Returns(reply.Task);
            h.Push(Incoming(s_room, 2));
            h.Push(Incoming(s_room, 3));

            reply.SetResult(OpStatus.NotFound);
            await Task.Yield();
            h.Time.Advance(s_interval);

            Assert.Equal([(s_room, 2L), (s_room, 3L)], Marks(h));
        }
    }

    [Fact]
    public async Task ARoomThatIsBackAfterARefusal_IsMarkedByTheNextMessage()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Answer(h, OpStatus.NotFound);
            h.Push(Incoming(s_room, 2));
            h.Time.Advance(s_interval);
            Answer(h, OpStatus.Ok);

            h.Push(Incoming(s_room, 3));

            Assert.Equal([(s_room, 2L), (s_room, 3L)], Marks(h));
            Assert.Equal(0, Row(h, s_room).UnreadCount);
        }
    }

    [Fact]
    public async Task ARefusal_DoesNotChangeTheCountThatIsShown_AndOpeningTheRoomAgainSendsNothing()
    {
        NotifyLevelWorkspaceHarness h = new([Room(s_room), Room(s_other) with { LastSeq = 5, UnreadCount = 3 }]);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            LoadBrings(h, s_other, Task.FromResult(Rows(1, 5)));
            Answer(h, OpStatus.NotFound);

            await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);

            Assert.Equal([(s_other, 5L)], Marks(h));
            Assert.Equal(3, Row(h, s_other).UnreadCount);

            h.Time.Advance(s_interval);
            await h.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
            await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);

            Assert.Equal([(s_other, 5L)], Marks(h));
            Assert.Equal(3, Row(h, s_other).UnreadCount);
        }
    }

    public enum Removal
    {
        RemovedByPush,
        LeftByThisDevice,
        MissingFromAList,
        CustomerConversationGone,
    }

    [Theory]
    [InlineData(Removal.RemovedByPush, false)]
    [InlineData(Removal.RemovedByPush, true)]
    [InlineData(Removal.LeftByThisDevice, true)]
    [InlineData(Removal.MissingFromAList, true)]
    [InlineData(Removal.CustomerConversationGone, false)]
    public async Task ARoomThatIsBackWithNothingNewAfterARefusal_IsMarkedWhenOpened(Removal removal, bool open)
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        ConversationRoomItem other = Room(s_other) with { LastSeq = 5, UnreadCount = 3 };
        NotifyLevelWorkspaceHarness h = new([Room(s_room), other], session: session);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            LoadBrings(h, s_other, Task.FromResult(Rows(1, 5)));
            Answer(h, OpStatus.Forbidden);
            await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
            Answer(h, OpStatus.Ok);
            if (!open)
            {
                await h.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
            }

            ListReports(h, Room(s_room));
            if (removal is Removal.RemovedByPush or Removal.LeftByThisDevice)
            {
                h.Session.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_other, removal == Removal.LeftByThisDevice);
            }
            else if (removal == Removal.CustomerConversationGone)
            {
                h.Session.OmnichannelConversationGone += Raise.Event<Action<Guid>>(s_other);
            }
            else
            {
                Reconnect(h);
            }

            Assert.DoesNotContain(h.Vm.ConversationList.Conversations, c => c.RoomId == s_other);
            h.Time.Advance(s_interval);
            ListReports(h, Room(s_room), other);
            Reconnect(h);
            await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);

            Assert.Equal([(s_other, 5L), (s_other, 5L)], Marks(h));
        }
    }

    [Fact]
    public async Task ARefusalThatAnswersAfterTheRoomWasRemovedAndCameBack_DoesNotHoldItsMarkBack()
    {
        ConversationRoomItem other = Room(s_other) with { LastSeq = 5, UnreadCount = 3 };
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        NotifyLevelWorkspaceHarness h = new([Room(s_room), other], session: session);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            LoadBrings(h, s_other, Task.FromResult(Rows(1, 5)));
            TaskCompletionSource<OpStatus> reply = new();
            _ = h.Session.MarkReadAsync(s_other, 5, Arg.Any<CancellationToken>()).Returns(reply.Task);
            // Ends only with the reply.
            Task opening = h.Vm.SelectRoomAsync(s_other);

            h.Session.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_other, false);
            h.Time.Advance(s_interval);
            ListReports(h, Room(s_room), other);
            Reconnect(h);
            await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
            Answer(h, OpStatus.Ok);
            Assert.Equal([(s_other, 5L)], Marks(h));

            reply.SetResult(OpStatus.Forbidden);
            await opening.ConfigureAwait(true);

            Assert.Equal([(s_other, 5L), (s_other, 5L)], Marks(h));
        }
    }

    [Fact]
    public async Task APositionStillOwedForARemovedRoom_IsNotSent()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        NotifyLevelWorkspaceHarness h = new([Room(s_room), Room(s_other) with { LastSeq = 5, UnreadCount = 3 }], session: session);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            LoadBrings(h, s_other, Task.FromResult(Rows(1, 5)));
            Answer(h, OpStatus.Unavailable);
            await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
            Answer(h, OpStatus.Ok);

            h.Session.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_other, false);
            h.Time.Advance(s_interval);
            h.Vm.Navigation.IsInView = false;

            Assert.Equal([(s_other, 5L)], Marks(h));
        }
    }

    private static async Task<NotifyLevelWorkspaceHarness> StartWithARowAsync(IWorkspaceSession connection)
    {
        NotifyLevelWorkspaceHarness h = new([Room(s_room), Room(s_other)], session: connection);
        LoadBrings(h, s_room, Task.FromResult(Rows(1, 1)));
        await h.Vm.InitializeAsync().ConfigureAwait(true);
        return h;
    }

    private static IReadOnlyList<ChatMessageItem> Rows(long from, long to)
    {
        List<ChatMessageItem> rows = [];
        for (long seq = from; seq <= to; seq++)
        {
            rows.Add(Incoming(s_room, seq));
        }

        return rows;
    }

    private static void LoadBrings(NotifyLevelWorkspaceHarness h, Guid roomId, Task<IReadOnlyList<ChatMessageItem>> rows)
        => _ = h.Session.LoadMessagesAsync(roomId, Arg.Any<CancellationToken>()).Returns(rows);

    private static void ListReports(NotifyLevelWorkspaceHarness h, params ConversationRoomItem[] rooms)
        => _ = h.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));

    private static void Reconnect(NotifyLevelWorkspaceHarness h)
        => ((ISessionConnectionWorkspaceSession)h.Session).ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);

    private static async Task<NotifyLevelWorkspaceHarness> StartAsync(IWorkspaceSession? connection = null)
    {
        NotifyLevelWorkspaceHarness h = new([Room(s_room), Room(s_other)], session: connection);
        await h.Vm.InitializeAsync().ConfigureAwait(true);
        Assert.Equal(s_room, h.Vm.Room.ActiveRoomId);
        return h;
    }

    private static ConversationRoomItem Room(Guid id) => NotifyLevelWorkspaceHarness.Room(id, ConversationKind.PrivateChannel, NotifyLevel.All);

    private static ChatMessageItem Incoming(Guid roomId, long seq) => NotifyLevelWorkspaceHarness.Incoming(roomId, seq);

    private static void Answer(NotifyLevelWorkspaceHarness h, OpStatus status)
        => _ = h.Session.MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(status));

    private static ConversationListItemViewModel Row(NotifyLevelWorkspaceHarness h, Guid roomId)
        => h.Vm.ConversationList.Conversations.Single(c => c.RoomId == roomId);

    private static List<(Guid Room, long Seq)> Marks(NotifyLevelWorkspaceHarness h)
        => [.. h.Session.ReceivedCalls()
            .Where(static call => call.GetMethodInfo().Name == nameof(IWorkspaceSession.MarkReadAsync))
            .Select(static call => ((Guid)call.GetArguments()[0]!, (long)call.GetArguments()[1]!))];

    /// <summary>A clock that knows which of its timers are not disposed.</summary>
    private sealed class TimerWatch : FakeTimeProvider
    {
        private readonly List<(TimeSpan Due, Watched Timer)> _timers = [];

        public int Waiting(TimeSpan due) => _timers.Count(t => t.Due == due && !t.Timer.IsDisposed);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Watched timer = new(base.CreateTimer(callback, state, dueTime, period));
            _timers.Add((dueTime, timer));
            return timer;
        }

        private sealed class Watched(ITimer timer) : ITimer
        {
            public bool IsDisposed { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(dueTime, period);

            public void Dispose()
            {
                this.IsDisposed = true;
                timer.Dispose();
            }

            public ValueTask DisposeAsync()
            {
                this.IsDisposed = true;
                return timer.DisposeAsync();
            }
        }
    }
}
