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
using Nx.UI.Core.Models;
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
}
