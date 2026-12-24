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
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Socket.Chat;
using Nx.UI.Core.Localization;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>The open group follows a change somebody else made to who is in it.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomMembersLiveUpdateTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000b001");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000b002");
    private static readonly Guid s_owner = Guid.Parse("01930000-0000-7000-8000-00000000b011");
    private static readonly Guid s_lan = Guid.Parse("01930000-0000-7000-8000-00000000b012");
    private static readonly Guid s_minh = Guid.Parse("01930000-0000-7000-8000-00000000b013");

    [SingleThreadFact]
    public async Task SomebodyJoinsAndLeaves_TheCountRowsAndMentionListFollow_AndThePageAndTheDraftStay()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = scene.Vm;
            vm.Room.DetailsDrawer.SubPane = DetailsSubPane.Members;
            vm.MessageComposer.ComposerText = "chào @";
            Assert.DoesNotContain(vm.MessageComposer.Autocomplete.Suggestions, s => s.TargetMemberId == s_minh);

            scene.Members = [scene.Me(RoomMemberRole.Member), Owner, Minh];
            scene.Push(s_room);
            await scene.ElapseAsync().ConfigureAwait(true);

            Assert.Equal([SessionHarness.Me, s_owner, s_minh], vm.Room.RoomMembers.Entries.Select(e => e.MemberId));
            Assert.Equal(new LocalizationService().FormatMemberCount(3), vm.Room.RoomMembers.CountText);
            Assert.Contains(vm.MessageComposer.Autocomplete.Suggestions, s => s.TargetMemberId == s_minh);
            Assert.DoesNotContain(vm.MessageComposer.Autocomplete.Suggestions, s => s.TargetMemberId == s_lan);
            Assert.Equal(DetailsSubPane.Members, vm.Room.DetailsDrawer.SubPane);
            Assert.Equal("chào @", vm.MessageComposer.ComposerText);

            scene.Members = [scene.Me(RoomMemberRole.Member), Owner];
            scene.Push(s_room);
            await scene.ElapseAsync().ConfigureAwait(true);

            Assert.Equal(2, vm.Room.RoomMembers.Entries.Count);
            Assert.Equal(new LocalizationService().FormatMemberCount(2), vm.Room.RoomMembers.CountText);
            Assert.Contains(new LocalizationService().FormatMemberCount(2), vm.Room.ActiveRoomSubtitle, StringComparison.Ordinal);
            Assert.DoesNotContain(vm.MessageComposer.Autocomplete.Suggestions, s => s.TargetMemberId == s_minh);
        }
    }

    [SingleThreadFact]
    public async Task TenEventsMakeOneLoad_AndEventsDuringALoadMakeOneMore()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            int before = scene.Loads;
            for (int i = 0; i < 10; i++)
            {
                scene.Push(s_room);
            }

            Assert.Equal(before, scene.Loads);
            await scene.ElapseAsync().ConfigureAwait(true);
            Assert.Equal(before + 1, scene.Loads);

            TaskCompletionSource held = scene.HoldNextLoad();
            scene.Push(s_room);
            await scene.ElapseAsync().ConfigureAwait(true);
            for (int i = 0; i < 10; i++)
            {
                scene.Push(s_room);
            }

            await scene.ElapseAsync().ConfigureAwait(true);
            Assert.Equal(before + 2, scene.Loads);

            held.SetResult();
            await scene.ElapseUntilAsync(() => scene.Loads == before + 3).ConfigureAwait(true);
            await scene.ElapseAsync().ConfigureAwait(true);
            Assert.Equal(before + 3, scene.Loads);
        }
    }

    [SingleThreadFact]
    public async Task AnEventForARoomThatIsNotOpen_LoadsNothing()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            int before = scene.Loads;

            scene.Push(s_other);
            await scene.ElapseAsync().ConfigureAwait(true);

            Assert.Equal(before, scene.Loads);

            // Nor does it take the place of one for the open room that is still waiting.
            scene.Push(s_room);
            scene.Push(s_other);
            await scene.ElapseAsync().ConfigureAwait(true);

            Assert.Equal(before + 1, scene.Loads);
        }
    }

    [SingleThreadFact]
    public async Task AnAnswerThatArrivesAfterAnotherRoomWasOpened_ChangesNothingThere()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            TaskCompletionSource held = scene.HoldNextLoad();
            scene.Members = [scene.Me(RoomMemberRole.Member), Owner, Lan, Minh];
            int opened = scene.Loads;
            scene.Push(s_room);
            await scene.ElapseAsync().ConfigureAwait(true);
            // The held read is the reload's: without it the open below would wait for it.
            Assert.Equal(opened + 1, scene.Loads);

            scene.Members = [scene.Me(RoomMemberRole.Member), Owner];
            await scene.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
            string count = scene.Vm.Room.RoomMembers.CountText;
            string subtitle = scene.Vm.Room.ActiveRoomSubtitle;
            int mostRows = 0;
            scene.Vm.Room.RoomMembers.Entries.CollectionChanged += (_, _) => mostRows = Math.Max(mostRows, scene.Vm.Room.RoomMembers.Entries.Count);

            held.SetResult();
            // The next read can only start once the held one is done with: that is the signal that it was.
            int loads = scene.Loads;
            scene.Push(s_other);
            await scene.ElapseUntilAsync(() => scene.Loads > loads).ConfigureAwait(true);
            await scene.ElapseAsync().ConfigureAwait(true);

            Assert.InRange(mostRows, 0, 2);
            Assert.Equal(2, scene.Vm.Room.RoomMembers.Entries.Count);
            Assert.Equal(count, scene.Vm.Room.RoomMembers.CountText);
            Assert.Equal(subtitle, scene.Vm.Room.ActiveRoomSubtitle);
        }
    }

    [SingleThreadFact]
    public async Task PromotedAndDemoted_TheControlsAndRowsFollowWithoutReopening()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = scene.Vm;
            Assert.False(vm.Room.CanManageActiveRoom);
            Assert.False(vm.Room.RoomMembers.Entries.Single(e => e.MemberId == s_lan).CanManageTarget);

            scene.MyRole = RoomMemberRole.Moderator;
            await scene.PushMyRoomAsync().ConfigureAwait(true);

            Assert.True(vm.Room.CanManageActiveRoom);
            Assert.True(vm.Room.CanEditActiveRoomInfo);
            Assert.True(vm.Room.RoomMembers.Entries.Single(e => e.MemberId == s_lan).CanManageTarget);

            scene.MyRole = RoomMemberRole.Member;
            await scene.PushMyRoomAsync().ConfigureAwait(true);

            Assert.False(vm.Room.CanManageActiveRoom);
            Assert.False(vm.Room.RoomMembers.Entries.Single(e => e.MemberId == s_lan).CanManageTarget);
        }
    }

    [SingleThreadFact]
    public async Task ARoleChange_TheRowsOfTheTimelineFollow_ForTheLeaderBadgeAndForRemoving()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            scene.Receive(s_lan);
            MessageEntryViewModel Row() => scene.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();
            Assert.False(Row().ShowAdminKeyBadge);
            Assert.False(Row().CanRecallMessage);

            // Somebody else becomes a moderator: only the member list says so.
            scene.Members = [scene.Me(RoomMemberRole.Member), Owner, Lan with { Role = RoomMemberRole.Moderator }];
            scene.Push(s_room);
            await scene.ElapseUntilAsync(() => Row().ShowAdminKeyBadge).ConfigureAwait(true);

            scene.MyRole = RoomMemberRole.Moderator;
            await scene.PushMyRoomAsync().ConfigureAwait(true);

            Assert.True(Row().CanRecallMessage);
        }
    }

    [SingleThreadFact]
    public async Task ASyncedRoomWithFewerMembers_ShowsTheNewCount_NotTheOldListsLength()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            scene.MemberCount = 2;
            await scene.PushMyRoomAsync().ConfigureAwait(true);

            Assert.Equal(new LocalizationService().FormatMemberCount(2), scene.Vm.Room.RoomMembers.CountText);
        }
    }

    private static RoomMemberSnapshot Owner => new(s_owner, "Chủ", RoomMemberRole.Owner, Guid.Empty);

    private static RoomMemberSnapshot Lan => new(s_lan, "Lan", RoomMemberRole.Member, Guid.Empty);

    private static RoomMemberSnapshot Minh => new(s_minh, "Minh", RoomMemberRole.Member, Guid.Empty);

    /// <summary>A real session over a substituted socket, under a workspace with a group open.</summary>
    private sealed class Scene : IAsyncDisposable
    {
        private readonly SessionHarness _harness = new([]);
        private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 3, 0, 0, TimeSpan.Zero));
        private TaskCompletionSource? _hold;
        private TaskCompletionSource _roomsApplied = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public WorkspaceViewModel Vm { get; private set; } = null!;

        public RoomMemberSnapshot[] Members { get; set; } = [];

        public RoomMemberRole MyRole { get; set; } = RoomMemberRole.Member;

        public int MemberCount { get; set; } = 3;

        public int Loads { get; private set; }

        public RoomMemberSnapshot Me(RoomMemberRole role) => new(SessionHarness.Me, "Tôi", role, Guid.Empty);

        public static async Task<Scene> OpenAsync()
        {
            Scene scene = new();
            scene.Members = [scene.Me(RoomMemberRole.Member), Owner, Lan];
            _ = scene._harness.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ => scene.Rooms());
            _ = scene._harness.Socket.Rooms.ListRoomMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(_ => scene.ListAsync());
            _ = scene._harness.Socket.Contacts.SyncContactsAsync(Arg.Any<CancellationToken>())
                .Returns(new SyncContactsOutcome(OpStatus.Ok, true, [], [], [], []));
            // The history answers, so the room counts as loaded and its rows are rebuilt as in the app.
            _ = scene._harness.Socket.Messages.SyncRoomAsync(default, default)
                .ReturnsForAnyArgs(new SyncRoomOutcome(OpStatus.Ok, s_room, HasMore: false, Messages: []));
            _ = scene._harness.Socket.Rooms.ListRoomBoardItemsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns((OpStatus.Ok, []));
            scene.Vm = new WorkspaceViewModel(
                scene._harness.Session,
                new SynchronousUIDispatcher(),
                new LocalizationService(),
                new InMemoryFilePickerService(),
                scene._time);
            await scene.Vm.InitializeAsync().ConfigureAwait(true);
            await scene.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
            Assert.Equal(3, scene.Vm.Room.RoomMembers.Entries.Count);
            scene._harness.Session.RoomPreferencesChanged += _ => scene._roomsApplied.TrySetResult();
            return scene;
        }

        public void Push(Guid roomId) => _harness.PushRoomMembersChanged(roomId);

        public void Receive(Guid senderId)
            => _harness.PushTimeline(new ChatTimelinePush(
                s_room,
                2,
                RoomTimelineEventKind.MessageCreated,
                new ChatMessageSnapshot(Guid.CreateVersion7(), s_room, 2, 2, senderId, Guid.CreateVersion7(), MessageKind.User, Guid.Empty, "chào", [], false, _time.GetUtcNow().ToUnixTimeMilliseconds(), 0, false)));

        public TaskCompletionSource HoldNextLoad() => _hold = new TaskCompletionSource();

        // Past the quiet window, and whatever the reload posted to this thread has run.
        public async Task ElapseAsync()
        {
            _time.Advance(TimeSpan.FromMilliseconds(300));
            for (int i = 0; i < 20; i++)
            {
                await Task.Yield();
            }
        }

        public async Task ElapseUntilAsync(Func<bool> done)
        {
            using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
            while (!done())
            {
                await this.ElapseAsync().ConfigureAwait(true);
                await Task.Delay(10, limit.Token).ConfigureAwait(true);
            }
        }

        // The room list push the server sends the member whose role changed; the session syncs its rooms after it.
        public async Task PushMyRoomAsync()
        {
            _roomsApplied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _harness.PushRoomList(new ChatRoomListPush(s_room, RoomListChangeKind.MetadataUpdated, 0, 0, 2));
            await _roomsApplied.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        }

        public async ValueTask DisposeAsync()
        {
            await this.Vm.DisposeAsync().ConfigureAwait(true);
            await _harness.DisposeAsync().ConfigureAwait(true);
        }

        private async Task<(OpStatus Status, IReadOnlyList<RoomMemberSnapshot> Members)> ListAsync()
        {
            this.Loads++;
            RoomMemberSnapshot[] answer = this.Members;
            if (_hold is { } hold)
            {
                _hold = null;
                await hold.Task.ConfigureAwait(false);
            }

            return (OpStatus.Ok, answer);
        }

        private SyncRoomsOutcome Rooms()
            => new(
                OpStatus.Ok,
                [
                    new ChatRoomSummarySnapshot(s_room, RoomKind.PrivateChannel, "Nhóm", string.Empty, Guid.Empty, 1, this.MemberCount, this.MyRole, 1, 0, 0, 0, MemberPermissions: RoomMemberPermissions.SendMessages),
                    new ChatRoomSummarySnapshot(s_other, RoomKind.PrivateChannel, "Khác", string.Empty, Guid.Empty, 1, 2, RoomMemberRole.Member, 1, 0, 0, 0),
                ]);
    }
}
