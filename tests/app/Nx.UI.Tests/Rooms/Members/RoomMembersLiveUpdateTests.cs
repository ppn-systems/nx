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
using Nx.Socket.Chat.Contacts;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Rooms;
using Nx.UI.Core.Localization;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Rooms.Members;

/// <summary>The open group follows a change somebody else made to who is in it.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomMembersLiveUpdateTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000b001");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000b002");
    private static readonly Guid s_owner = Guid.Parse("01930000-0000-7000-8000-00000000b011");
    private static readonly Guid s_lan = Guid.Parse("01930000-0000-7000-8000-00000000b012");
    private static readonly Guid s_picture = Guid.Parse("01930000-0000-7000-8000-00000000b021");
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
            await scene.WaitForAsync(() => vm.Room.RoomMembers.Entries.Any(e => e.MemberId == s_minh)).ConfigureAwait(true);

            Assert.Equal([SessionHarness.Me, s_owner, s_minh], vm.Room.RoomMembers.Entries.Select(e => e.MemberId));
            Assert.Equal(new LocalizationService().FormatMemberCount(3), vm.Room.RoomMembers.CountText);
            Assert.Contains(vm.MessageComposer.Autocomplete.Suggestions, s => s.TargetMemberId == s_minh);
            Assert.DoesNotContain(vm.MessageComposer.Autocomplete.Suggestions, s => s.TargetMemberId == s_lan);
            Assert.Equal(DetailsSubPane.Members, vm.Room.DetailsDrawer.SubPane);
            Assert.Equal("chào @", vm.MessageComposer.ComposerText);

            scene.Members = [scene.Me(RoomMemberRole.Member), Owner];
            scene.Push(s_room);
            await scene.ElapseAsync().ConfigureAwait(true);
            await scene.WaitForAsync(() => vm.Room.RoomMembers.Entries.Count == 2).ConfigureAwait(true);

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
            await scene.WaitForAsync(() => scene.Loads > before).ConfigureAwait(true);
            Assert.Equal(before + 1, scene.Loads);

            TaskCompletionSource held = scene.HoldNextLoad();
            scene.Push(s_room);
            await scene.ElapseAsync().ConfigureAwait(true);
            // The held read must be running before the next events, or they join it instead of following it.
            await scene.WaitForAsync(() => scene.Loads > before + 1).ConfigureAwait(true);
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
            int waits = scene.Waits;

            scene.Push(s_other);
            // Not even the quiet window starts for it.
            Assert.Equal(waits, scene.Waits);
            await scene.ElapseAsync().ConfigureAwait(true);

            Assert.Equal(before, scene.Loads);

            // Nor does it take the place of one for the open room that is still waiting.
            scene.Push(s_room);
            scene.Push(s_other);
            await scene.ElapseAsync().ConfigureAwait(true);
            await scene.WaitForAsync(() => scene.Loads > before).ConfigureAwait(true);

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
            await scene.WaitForAsync(() => scene.Loads > opened).ConfigureAwait(true);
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

            // The room that was left, before its members are read again, still says what it said.
            TaskCompletionSource reading = scene.HoldNextLoad();
            Task opening = scene.Vm.SelectRoomAsync(s_room);
            Assert.Contains(new LocalizationService().FormatMemberCount(3), scene.Vm.Room.ActiveRoomSubtitle, StringComparison.Ordinal);
            reading.SetResult();
            await opening.ConfigureAwait(true);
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
    public async Task AReadTheServerDidNotAnswer_ChangesNeitherTheCountNorTheRows()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = scene.Vm;
            vm.MessageComposer.ComposerText = "@";
            scene.MemberCount = 10;
            await scene.PushMyRoomAsync().ConfigureAwait(true);
            Guid?[] mentions = [.. vm.MessageComposer.Autocomplete.Suggestions.Select(s => s.TargetMemberId)];

            // Refused, then not answered at all: the session has the stored copy both times.
            foreach (bool throws in new[] { false, true })
            {
                scene.Refuse(throws);
                int loads = scene.Loads;
                scene.Push(s_room);
                await scene.ElapseAsync().ConfigureAwait(true);
                await scene.WaitForAsync(() => scene.Loads > loads).ConfigureAwait(true);
                // A second read starts only when the first is done with: now what the first left can be judged.
                scene.Push(s_room);
                await scene.ElapseUntilAsync(() => scene.Loads > loads + 1).ConfigureAwait(true);

                Assert.Equal(loads + 2, scene.Loads);
                Assert.Equal(new LocalizationService().FormatMemberCount(10), vm.Room.RoomMembers.CountText);
                Assert.Contains(new LocalizationService().FormatMemberCount(10), vm.Room.ActiveRoomSubtitle, StringComparison.Ordinal);
                Assert.Equal(3, vm.Room.RoomMembers.Entries.Count);
                Assert.Equal(mentions, vm.MessageComposer.Autocomplete.Suggestions.Select(s => s.TargetMemberId));
            }
        }
    }

    [SingleThreadFact]
    public async Task AReadTheServerDidNotAnswer_WithNothingStored_DoesNotShowAnEmptyGroup()
    {
        Scene scene = await Scene.OpenAsync(refused: true).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            int loads = scene.Loads;
            scene.Push(s_room);
            await scene.ElapseAsync().ConfigureAwait(true);
            await scene.WaitForAsync(() => scene.Loads > loads).ConfigureAwait(true);
            // A second read starts only when the first is done with: now what the first left can be judged.
            scene.Push(s_room);
            await scene.ElapseUntilAsync(() => scene.Loads > loads + 1).ConfigureAwait(true);

            Assert.Equal(new LocalizationService().FormatMemberCount(3), scene.Vm.Room.RoomMembers.CountText);
            Assert.Contains(new LocalizationService().FormatMemberCount(3), scene.Vm.Room.ActiveRoomSubtitle, StringComparison.Ordinal);
        }
    }

    [SingleThreadTheory]
    [InlineData(0d, 300)]
    [InlineData(0.5d, 650)]
    [InlineData(1d, 1000)]
    public async Task TheFirstReadWaitsTheQuietWindowAndARandomPart(double jitter, int milliseconds)
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            scene.Vm.Room.ReloadJitter = () => jitter;
            int before = scene.Loads;

            int waits = scene.Waits;
            scene.Push(s_room);
            Assert.Equal(waits + 1, scene.Waits);
            ClockWait quiet = scene.LatestWait;
            // The wait itself is judged: a read that started early may not have reached the server yet.
            await scene.ElapseAsync(TimeSpan.FromMilliseconds(milliseconds - 1)).ConfigureAwait(true);
            Assert.False(quiet.IsOver);
            Assert.Equal(before, scene.Loads);
            await scene.ElapseAsync(TimeSpan.FromMilliseconds(1)).ConfigureAwait(true);
            Assert.True(quiet.IsOver);
            await scene.WaitForAsync(() => scene.Loads > before).ConfigureAwait(true);

            Assert.Equal(before + 1, scene.Loads);
        }
    }

    [SingleThreadFact]
    public async Task TheNextReadOfARoomStartsNoSoonerThanFiveSecondsAfterTheLastEnded()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            int before = scene.Loads;
            TaskCompletionSource held = scene.HoldNextLoad();
            scene.Members = [scene.Me(RoomMemberRole.Member), Owner, Lan, Minh];
            scene.Push(s_room);
            await scene.ElapseAsync(TimeSpan.FromMilliseconds(300)).ConfigureAwait(true);
            // It must be running before the next change, or the two make one read and no second one follows.
            await scene.WaitForAsync(() => scene.Loads > before).ConfigureAwait(true);
            // Slow: the gap counts from its end.
            await scene.ElapseAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            scene.Push(s_room);
            int waits = scene.Waits;
            held.SetResult();
            // The read ends some turns after its rows show. The wait for the next read is set as it ends, which is
            // where the gap counts from.
            await scene.WaitForAsync(() => scene.Waits > waits).ConfigureAwait(true);
            Assert.Equal(4, scene.Vm.Room.RoomMembers.Entries.Count);
            ClockWait gap = scene.LatestWait;
            await scene.ElapseAsync(TimeSpan.FromMilliseconds(4999)).ConfigureAwait(true);
            Assert.False(gap.IsOver);
            Assert.Equal(before + 1, scene.Loads);

            await scene.ElapseAsync(TimeSpan.FromMilliseconds(1)).ConfigureAwait(true);
            Assert.True(gap.IsOver);
            await scene.WaitForAsync(() => scene.Loads > before + 1).ConfigureAwait(true);
            Assert.Equal(before + 2, scene.Loads);

            // Another room has had no read, so it does not wait for this one's gap.
            await scene.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
            int other = scene.Loads;
            scene.Push(s_other);
            await scene.ElapseAsync(TimeSpan.FromMilliseconds(300)).ConfigureAwait(true);
            await scene.WaitForAsync(() => scene.Loads > other).ConfigureAwait(true);
            Assert.Equal(other + 1, scene.Loads);
        }
    }

    [SingleThreadFact]
    public async Task ARoomEvent_FollowsTheSamePath_AndMakesOneReadWithTheMembersEvent()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            scene.Receive(s_lan);
            MessageEntryViewModel Row() => scene.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First();
            Assert.False(Row().ShowAdminKeyBadge);
            int before = scene.Loads;

            // The portal appoints an owner: it says so with a room event alone.
            scene.Members = [scene.Me(RoomMemberRole.Member), Owner, Lan with { Role = RoomMemberRole.Owner }];
            scene.Receive(s_owner, MessageKind.System);
            await scene.ElapseUntilAsync(() => Row().ShowAdminKeyBadge).ConfigureAwait(true);
            await scene.ElapseAsync().ConfigureAwait(true);
            Assert.Equal(before + 1, scene.Loads);

            scene.Receive(s_owner, MessageKind.System);
            scene.Push(s_room);
            await scene.ElapseAsync().ConfigureAwait(true);
            await scene.WaitForAsync(() => scene.Loads > before + 1).ConfigureAwait(true);
            await scene.ElapseAsync().ConfigureAwait(true);

            Assert.Equal(before + 2, scene.Loads);
        }
    }

    [SingleThreadFact]
    public async Task TheMembersOwnChange_TheHeaderAndTheSidebarFollowTheSameRead()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            scene.Members = [scene.Me(RoomMemberRole.Member), Owner];

            // What adding and removing people call once the server has done it.
            Assert.True(await scene.Vm.Room.RoomMembers.ReloadAndCountAsync().ConfigureAwait(true));

            Assert.Contains(new LocalizationService().FormatMemberCount(2), scene.Vm.Room.ActiveRoomSubtitle, StringComparison.Ordinal);
            // The room's record follows too: it is what a reopening shows before anything is read.
            await scene.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
            TaskCompletionSource reading = scene.HoldNextLoad();
            Task opening = scene.Vm.SelectRoomAsync(s_room);
            Assert.Contains(new LocalizationService().FormatMemberCount(2), scene.Vm.Room.ActiveRoomSubtitle, StringComparison.Ordinal);
            reading.SetResult();
            await opening.ConfigureAwait(true);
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

    [SingleThreadFact]
    public async Task AReloadThatChangesAPicture_BuildsTheRowsOnce_AndOneThatChangesNothingNotAtAll()
    {
        Scene scene = await Scene.OpenAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            scene.Receive(s_lan);
            int builds = 0;
            scene.Vm.MessageTimeline.RowsBuilt += () => builds++;
            async Task ReloadAsync()
            {
                int loads = scene.Loads;
                scene.Push(s_room);
                await scene.ElapseAsync().ConfigureAwait(true);
                await scene.WaitForAsync(() => scene.Loads > loads).ConfigureAwait(true);
                // A second read starts only when the first is done with: now what the first did can be judged.
                scene.Push(s_room);
                await scene.ElapseUntilAsync(() => scene.Loads > loads + 1).ConfigureAwait(true);
                await scene.ElapseAsync().ConfigureAwait(true);
            }

            await ReloadAsync().ConfigureAwait(true);
            Assert.Equal(0, builds);

            scene.Members = [scene.Me(RoomMemberRole.Member), Owner, Lan with { AvatarObjectId = s_picture }];
            await ReloadAsync().ConfigureAwait(true);
            Assert.Equal(1, builds);

            // Taken away again: once more.
            scene.Members = [scene.Me(RoomMemberRole.Member), Owner, Lan];
            await ReloadAsync().ConfigureAwait(true);
            Assert.Equal(2, builds);
        }
    }

    private static RoomMemberSnapshot Owner => new(s_owner, "Chủ", RoomMemberRole.Owner, Guid.Empty);

    private static RoomMemberSnapshot Lan => new(s_lan, "Lan", RoomMemberRole.Member, Guid.Empty);

    private static RoomMemberSnapshot Minh => new(s_minh, "Minh", RoomMemberRole.Member, Guid.Empty);

    /// <summary>A real session over a substituted socket, under a workspace with a group open.</summary>
    private sealed class Scene : IAsyncDisposable
    {
        private readonly SessionHarness _harness = new([]);
        private readonly CountingTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 3, 0, 0, TimeSpan.Zero));
        private TaskCompletionSource? _hold;
        private bool _refused;
        private bool _throws;
        private int _seq;
        private TaskCompletionSource _roomsApplied = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public WorkspaceViewModel Vm { get; private set; } = null!;

        public RoomMemberSnapshot[] Members { get; set; } = [];

        public RoomMemberRole MyRole { get; set; } = RoomMemberRole.Member;

        public int MemberCount { get; set; } = 3;

        public int Loads { get; private set; }

        // The waits set on the fake clock so far.
        public int Waits => _time.Timers;

        public ClockWait LatestWait => _time.Latest!;

        public RoomMemberSnapshot Me(RoomMemberRole role) => new(SessionHarness.Me, "Tôi", role, Guid.Empty);

        // The next reads are refused, or end in an error: the session then has only the stored copy.
        public void Refuse(bool throws) => (_refused, _throws) = (true, throws);

        public static async Task<Scene> OpenAsync(bool refused = false)
        {
            Scene scene = new() { _refused = refused };
            scene.Members = [scene.Me(RoomMemberRole.Member), Owner, Lan];
            _ = scene._harness.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ => scene.Rooms());
            _ = scene._harness.Socket.Rooms.ListRoomMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(_ => scene.ListAsync());
            _ = scene._harness.Socket.Contacts.SyncContactsAsync(Arg.Any<CancellationToken>())
                .Returns(new SyncContactsOutcome(OpStatus.Ok, true, [], [], [], []));
            // The history answers, so the room counts as loaded and its rows are rebuilt as in the app.
            _ = scene._harness.Socket.Messages.SyncRoomAsync(default, default)
                .ReturnsForAnyArgs(new SyncRoomOutcome(OpStatus.Ok, HasMore: false, Messages: []));
            _ = scene._harness.Socket.Rooms.ListRoomBoardItemsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns((OpStatus.Ok, []));
            scene.Vm = new WorkspaceViewModel(
                scene._harness.Session,
                new FakeSynchronousUIDispatcher(),
                new LocalizationService(),
                new FakeFilePickerService(),
                scene._time);
            await scene.Vm.InitializeAsync().ConfigureAwait(true);
            await scene.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
            Assert.Equal(refused ? 0 : 3, scene.Vm.Room.RoomMembers.Entries.Count);
            scene.Vm.Room.ReloadJitter = static () => 0d;
            scene._harness.Session.RoomPreferences.RoomPreferencesChanged += _ => scene._roomsApplied.TrySetResult();
            return scene;
        }

        public void Push(Guid roomId) => _harness.PushRoomMembersChanged(roomId);

        public void Receive(Guid senderId, MessageKind kind = MessageKind.User)
            => _harness.PushTimeline(new ChatTimelinePush(
                new ChatMessageSnapshot(Guid.CreateVersion7(), s_room, ++_seq + 1, _seq + 1, senderId, Guid.CreateVersion7(), kind, Guid.Empty, "chào", [], false, _time.GetUtcNow().ToUnixTimeMilliseconds(), 0, false)));

        public TaskCompletionSource HoldNextLoad() => _hold = new TaskCompletionSource();

        // By default past the quiet window and the gap. The turns it gives this thread are no proof that what became
        // due has run: wait for that with WaitForAsync.
        public async Task ElapseAsync(TimeSpan? by = null)
        {
            _time.Advance(by ?? TimeSpan.FromSeconds(5));
            for (int i = 0; i < 20; i++)
            {
                await Task.Yield();
            }
        }

        public async Task ElapseUntilAsync(Func<bool> done, TimeSpan? by = null)
        {
            using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
            while (!done())
            {
                await this.ElapseAsync(by).ConfigureAwait(true);
                await Task.Delay(10, limit.Token).ConfigureAwait(true);
            }
        }

        // With the clock standing still, so that only what was already due can make the condition true.
        public Task WaitForAsync(Func<bool> done) => this.ElapseUntilAsync(done, TimeSpan.Zero);

        // The room list push the server sends the member whose role changed; the session syncs its rooms after it.
        public async Task PushMyRoomAsync()
        {
            _roomsApplied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _harness.PushRoomList(new ChatRoomListPush(s_room, RoomListChangeKind.MetadataUpdated, 0, 0));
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
            if (_refused)
            {
                return _throws ? throw new TimeoutException() : (OpStatus.RateLimited, []);
            }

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

    /// <summary>One wait set on the fake clock.</summary>
    private sealed class ClockWait
    {
        public bool IsOver { get; set; }
    }

    private sealed class CountingTimeProvider(DateTimeOffset start) : FakeTimeProvider(start)
    {
        private int _timers;

        public int Timers => Volatile.Read(ref _timers);

        public ClockWait? Latest { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ClockWait wait = new();
            ITimer timer = base.CreateTimer(
                value =>
                {
                    wait.IsOver = true;
                    callback(value);
                },
                state,
                dueTime,
                period);
            this.Latest = wait;
            _ = Interlocked.Increment(ref _timers);
            return timer;
        }
    }
}
