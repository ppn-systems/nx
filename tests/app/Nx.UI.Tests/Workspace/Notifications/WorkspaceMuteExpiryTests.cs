// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures.Threading;
using Xunit;

namespace Nx.UI.Tests.Workspace.Notifications;

public sealed class WorkspaceMuteExpiryTests
{
    private static readonly Guid s_active = NotifyLevelWorkspaceHarness.ActiveRoom;
    private static readonly Guid s_other = NotifyLevelWorkspaceHarness.OtherRoom;
    private static readonly DateTimeOffset s_now = NotifyLevelWorkspaceHarness.Now;

    private static ConversationRoomItem Active(DateTimeOffset? until, bool muted = true)
        => NotifyLevelWorkspaceHarness.Room(s_active, ConversationKind.PublicChannel, NotifyLevel.Default) with { IsMuted = muted, MutedUntilUtc = until };

    private static async Task<NotifyLevelWorkspaceHarness> StartAsync(params ConversationRoomItem[] rooms)
    {
        NotifyLevelWorkspaceHarness h = new(rooms, new SingleThreadUIDispatcher());
        _ = h.Session.SetRoomPreferenceAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        await h.Vm.InitializeAsync().ConfigureAwait(true);
        await h.Vm.SelectRoomAsync(s_active).ConfigureAwait(true);
        return h;
    }

    private static TaskCompletionSource<bool> ExpectMuteChange(NotifyLevelWorkspaceHarness h)
    {
        TaskCompletionSource<bool> changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Vm.Room.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(h.Vm.Room.IsActiveRoomMuted))
            {
                _ = changed.TrySetResult(true);
            }
        };
        return changed;
    }

    [SingleThreadFact]
    public async Task IsActiveRoomMuted_OneHourMute_BecomesFalseAfterClockAdvancesAndRaisesPropertyChanged()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(Active(s_now.AddHours(1))).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            int raised = 0;
            h.Vm.Room.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(h.Vm.Room.IsActiveRoomMuted) ? 1 : 0;
            TaskCompletionSource<bool> changed = ExpectMuteChange(h);
            Assert.True(h.Vm.Room.IsActiveRoomMuted);

            h.Time.Advance(TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(59));
            Assert.True(h.Vm.Room.IsActiveRoomMuted);
            Assert.Equal(0, raised);

            h.Time.Advance(TimeSpan.FromSeconds(1));
            _ = await changed.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            Assert.False(h.Vm.Room.IsActiveRoomMuted);
            Assert.Equal(1, raised);
        }
    }

    [SingleThreadFact]
    public async Task IsActiveRoomMuted_IndefiniteMute_StaysTrueAfterManyDays()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(Active(DateTimeOffset.MaxValue)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Time.Advance(TimeSpan.FromDays(400));

            Assert.True(h.Vm.Room.IsActiveRoomMuted);
        }
    }

    [SingleThreadFact]
    public async Task ExpiredMute_OpenOrUnmute_OpensTheDurationPickerInsteadOfUnmuting()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(Active(s_now.AddMinutes(-1))).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.Room.MuteDialog.OpenOrUnmuteCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(h.Vm.Room.MuteDialog.IsOpen);
            _ = await h.Session.DidNotReceive().SetRoomPreferenceAsync(Arg.Any<Guid>(), Arg.Any<bool>(), 0L, Arg.Any<bool>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task TogglePin_ExpiredMute_SendsZeroMutedUntil()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(Active(s_now.AddMinutes(-1))).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.Room.RoomActions.TogglePinCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await h.Session.Received(1).SetRoomPreferenceAsync(s_active, true, 0L, false, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task TogglePin_ActiveMute_SendsTheStoredTimestamp()
    {
        DateTimeOffset until = s_now.AddHours(1);
        NotifyLevelWorkspaceHarness h = await StartAsync(Active(until)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.Room.RoomActions.TogglePinCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await h.Session.Received(1).SetRoomPreferenceAsync(s_active, true, until.ToUnixTimeMilliseconds(), false, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task PreferencesPush_FromAnotherDevice_UpdatesLevelMutePinAndHideAndRaisesPropertyChanged()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(
            Active(null, muted: false),
            NotifyLevelWorkspaceHarness.Room(s_other, ConversationKind.Direct, NotifyLevel.Default, unread: 4)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            int raised = 0;
            h.Vm.Room.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(h.Vm.Room.IsActiveRoomMuted) ? 1 : 0;
            Assert.False(h.Vm.Room.IsActiveRoomMuted);

            IReadOnlyList<ConversationRoomItem> fresh =
            [
                Active(s_now.AddHours(1)) with { IsPinned = true },
                NotifyLevelWorkspaceHarness.Room(s_other, ConversationKind.Direct, NotifyLevel.None) with { IsHidden = true, UnreadCount = 0 },
            ];
            h.Session.RoomPreferences.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(fresh);

            Assert.True(h.Vm.Room.IsActiveRoomMuted);
            Assert.True(raised >= 1);
            Assert.True(h.Vm.ConversationList.Conversations.Single(c => c.RoomId == s_active).IsPinned);
            Assert.True(h.Vm.Room.RoomActions.IsPinned);
            Assert.DoesNotContain(h.Vm.ConversationList.Conversations, c => c.RoomId == s_other);
            h.Push(NotifyLevelWorkspaceHarness.Incoming(s_other, 2));
            Assert.Empty(h.Candidates);
        }
    }

    [SingleThreadFact]
    public async Task IncomingMessage_AfterMuteExpiry_RaisesNotificationCandidate()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(
            Active(null, muted: false),
            NotifyLevelWorkspaceHarness.Room(s_other, ConversationKind.Direct, NotifyLevel.Default) with { IsMuted = true, MutedUntilUtc = s_now.AddHours(1) }).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Push(NotifyLevelWorkspaceHarness.Incoming(s_other, 2));
            Assert.Empty(h.Candidates);
            TaskCompletionSource<bool> changed = ExpectMuteChange(h);

            h.Time.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
            _ = await changed.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
            h.Push(NotifyLevelWorkspaceHarness.Incoming(s_other, 3) with { CreatedAtUtc = h.Time.GetUtcNow() });

            Assert.Equal([s_other], h.Candidates);
        }
    }
}
