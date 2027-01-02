// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Contacts;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Identity.Members;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>
/// A direct chat has no name on the server: everywhere it is titled with the other person's, through the real session,
/// its member directory and its local store.
/// </summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources; sessions and view models are disposed via await using.")]
public sealed class DirectRoomNameTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_second = Guid.Parse("01930000-0000-7000-8000-00000000d002");

    // Every id here starts with the same six digits, as members created together do.
    private static readonly Guid s_lan = SessionHarness.Other;
    private static readonly Guid s_minh = Guid.Parse("01930000-0000-7000-8000-00000000a0b2");

    private static readonly string s_standIn = new LocalizationService().Format("FallbackMemberNameFormat", "019300");

    [Fact]
    public async Task KnownPeers_WithTheSameIdStart_HaveTheirOwnNames_InTheListAndTheOpenRoom()
    {
        Scene scene = new();
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Lists(("Lan", s_lan), ("Minh", s_minh));
        scene.Serves(Direct(s_room, s_lan), Direct(s_second, s_minh));

        await scene.StartAsync().ConfigureAwait(true);
        await scene.UntilAsync(() => scene.Title(s_room) == "Lan" && scene.Title(s_second) == "Minh").ConfigureAwait(true);
        await scene.Vm.SelectRoomAsync(s_second).ConfigureAwait(true);

        scene.AssertOpen("Minh");
        _ = await scene.Harness.Socket.Members.Received(1).DirectoryPageAsync().ConfigureAwait(true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnknownPeer_KeepsTheStandIn_UntilTheAnswerComes(bool listed)
    {
        Scene scene = new();
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        TaskCompletionSource<MemberSearchSnapshot> directory = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<(OpStatus, MemberProfileSnapshot?)> profile = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = scene.Harness.Socket.Members.DirectoryPageAsync().Returns(directory.Task);
        _ = scene.Harness.Socket.Members.GetMemberProfileAsync(s_lan, Arg.Any<CancellationToken>()).Returns(profile.Task);
        scene.Serves(Direct(s_room, s_lan));
        await scene.StartAsync().ConfigureAwait(true);
        await scene.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
        scene.Ui.RunAll();
        scene.AssertOpen(s_standIn);

        // Either the listing has the peer, or only the lookup of the single member does.
        directory.SetResult(NameDirectory.Page(OpStatus.Ok, listed ? [Member("Lan", s_lan)] : []));
        profile.SetResult((OpStatus.Ok, new MemberProfileSnapshot(s_lan, "Lan", string.Empty, string.Empty, string.Empty, default, 0, 0, 0, Guid.Empty, Guid.Empty)));
        await scene.UntilAsync(() => scene.Title(s_room) == "Lan").ConfigureAwait(true);

        scene.AssertOpen("Lan");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ANameLearntWhileTheChatIsOnScreen_ChangesItWithoutReopening(bool byMemberList)
    {
        Scene scene = new();
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        _ = scene.Harness.Socket.Members.GetMemberProfileAsync(s_lan, Arg.Any<CancellationToken>())
            .Returns((OpStatus.Unavailable, null));
        _ = scene.Harness.Socket.Rooms.ListRoomMembersAsync(s_room, Arg.Any<CancellationToken>())
            .Returns((OpStatus.Unavailable, (IReadOnlyList<RoomMemberSnapshot>)[]));
        scene.Lists();
        scene.Serves(Direct(s_room, s_lan));
        await scene.StartAsync().ConfigureAwait(true);
        await scene.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
        _ = await scene.Harness.Session.MemberDirectory.ResolveMemberNamesAsync([s_lan]).ConfigureAwait(true);
        scene.Ui.RunAll();
        scene.AssertOpen(s_standIn);
        Assert.Equal(s_standIn, scene.Title(s_room));

        // The header and the details bind to these two, and are drawn again only when told.
        List<string?> told = [];
        scene.Vm.Room.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        if (byMemberList)
        {
            _ = scene.Harness.Socket.Rooms.ListRoomMembersAsync(s_room, Arg.Any<CancellationToken>())
                .Returns((OpStatus.Ok, (IReadOnlyList<RoomMemberSnapshot>)[new RoomMemberSnapshot(s_lan, "Lan", RoomMemberRole.Member, Guid.Empty)]));
            _ = await scene.Harness.Session.LoadMembersAsync(s_room).ConfigureAwait(true);
        }
        else
        {
            scene.Lists(("Lan", s_lan));
            _ = await scene.Harness.Session.MemberDirectory.SearchOrganizationMembersAsync(string.Empty).ConfigureAwait(true);
        }

        await scene.UntilAsync(() => scene.Title(s_room) == "Lan").ConfigureAwait(true);

        scene.AssertOpen("Lan");
        Assert.Contains(nameof(scene.Vm.Room.ActiveRoomTitle), told);
        Assert.Contains(nameof(scene.Vm.Room.ActiveRoomInitials), told);
    }

    [Theory]
    [InlineData("Lan")]
    [InlineData("")]
    public async Task AnOpenedProfile_NamesThePeerInTheListAndTheHeader(string answered)
    {
        ArgumentNullException.ThrowIfNull(answered);
        Scene scene = new();
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.OpenUnnamedAsync().ConfigureAwait(true);
        _ = scene.Harness.Socket.Members.GetMemberProfileAsync(s_lan, Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, Profile(answered)));

        _ = await scene.Harness.Session.Profile.GetMemberProfileAsync(s_lan).ConfigureAwait(true);

        // Only an erasure leaves a member without a name.
        string shown = answered.Length == 0 ? new LocalizationService().Get("ErasedMemberName") : answered;
        await scene.UntilAsync(() => scene.Title(s_room) == shown).ConfigureAwait(true);
        scene.AssertOpen(shown);
    }

    [Theory]
    [InlineData(OpStatus.NotFound)]
    [InlineData(OpStatus.Forbidden)]
    [InlineData(OpStatus.Unavailable)]
    public async Task ARefusedProfileRead_ChangesNothing(OpStatus status)
    {
        Scene scene = new();
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.OpenUnnamedAsync().ConfigureAwait(true);

        // Even a name that came with a refusal is not taken.
        _ = scene.Harness.Socket.Members.GetMemberProfileAsync(s_lan, Arg.Any<CancellationToken>())
            .Returns((status, Profile("Lan")));
        _ = await scene.Harness.Session.Profile.GetMemberProfileAsync(s_lan).ConfigureAwait(true);
        scene.Ui.RunAll();

        scene.AssertOpen(s_standIn);
        Assert.Equal(s_standIn, scene.Title(s_room));
    }

    [Fact]
    public async Task AFailedProfileRead_ChangesNothing()
    {
        Scene scene = new();
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.OpenUnnamedAsync().ConfigureAwait(true);
        _ = scene.Harness.Socket.Members.GetMemberProfileAsync(s_lan, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("offline"));

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => scene.Harness.Session.Profile.GetMemberProfileAsync(s_lan)).ConfigureAwait(true);
        scene.Ui.RunAll();

        scene.AssertOpen(s_standIn);
        Assert.Equal(s_standIn, scene.Title(s_room));
    }

    [Fact]
    public async Task ANameTheListTookFirst_StillReachesTheHeader()
    {
        Scene scene = new();
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.OpenUnnamedAsync().ConfigureAwait(true);

        // The name is learnt, and the news of it still waits when a contacts change replaces the list and names the rows.
        scene.Lists(("Lan", s_lan));
        _ = await scene.Harness.Session.MemberDirectory.SearchOrganizationMembersAsync(string.Empty).ConfigureAwait(true);
        _ = scene.Harness.Socket.Contacts.SyncContactsAsync(Arg.Any<CancellationToken>())
            .Returns(new SyncContactsOutcome(OpStatus.Ok, true, [], [], [], []));
        await scene.Vm.Contacts.RefreshAsync().ConfigureAwait(true);
        scene.AssertOpen(s_standIn);
        scene.Ui.RunAll();

        scene.AssertOpen("Lan");
    }

    [Fact]
    public async Task ARename_ReachesTheListTheHeaderTheComposerAndTheNotice()
    {
        Scene scene = new();
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Lists(("Lan", s_lan));
        scene.Serves(Direct(s_room, s_lan));
        await scene.StartAsync().ConfigureAwait(true);
        await scene.UntilAsync(() => scene.Title(s_room) == "Lan").ConfigureAwait(true);
        await scene.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);

        scene.Lists(("Bảo Ngọc", s_lan));
        _ = await scene.Harness.Session.MemberDirectory.SearchOrganizationMembersAsync(string.Empty).ConfigureAwait(true);
        await scene.UntilAsync(() => scene.Title(s_room) == "Bảo Ngọc").ConfigureAwait(true);

        scene.AssertOpen("Bảo Ngọc");
        Assert.Contains("Bảo Ngọc", scene.Vm.MessageComposer.ComposerWatermark, StringComparison.Ordinal);
        ChatTimelinePush push = Push(s_room, 2, s_lan);
        scene.Harness.PushTimeline(push with { Message = push.Message! with { MentionAll = true } });
        scene.Ui.RunAll();
        Assert.Equal("Bảo Ngọc", Assert.Single(scene.Notified));
    }

    [Fact]
    public async Task AnErasedPeer_IsShownAsErased()
    {
        Scene scene = new();
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Lists(("Lan", s_lan));
        scene.Serves(Direct(s_room, s_lan));
        await scene.StartAsync().ConfigureAwait(true);
        await scene.UntilAsync(() => scene.Title(s_room) == "Lan").ConfigureAwait(true);
        await scene.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
        ChatTimelinePush push = Push(s_room, 2, s_lan);

        scene.Harness.PushTimeline(push with { Message = push.Message! with { SenderErased = true } });
        string erased = new LocalizationService().Get("ErasedMemberName");
        await scene.UntilAsync(() => scene.Title(s_room) == erased).ConfigureAwait(true);

        scene.AssertOpen(erased);
    }

    [Fact]
    public async Task ARestartWithoutAConnection_ShowsTheRememberedName()
    {
        LoggedWorkspaceStore store = new() { OutlivesSessions = true };
        Scene earlier = new(store);
        await using (earlier.ConfigureAwait(true))
        {
            earlier.Lists(("Lan", s_lan));
            earlier.Serves(Direct(s_room, s_lan));
            await earlier.StartAsync().ConfigureAwait(true);
            await earlier.UntilAsync(() => earlier.Title(s_room) == "Lan").ConfigureAwait(true);
        }

        // The stored row keeps the stand-in: reading it names it again.
        Assert.Equal(s_standIn, Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).Title);

        Scene scene = new(store);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        _ = scene.Harness.Socket.Members.DirectoryPageAsync().ThrowsAsync(new InvalidOperationException("offline"));
        _ = scene.Harness.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("offline"));
        // A phone shows the list first: no room is opened, so nothing but the list asks for the name.
        await scene.StartAsync(compact: true).ConfigureAwait(true);

        await scene.UntilAsync(() => scene.Title(s_room) == "Lan").ConfigureAwait(true);
        Assert.False(scene.Vm.Room.HasSelectedRoom);
    }

    [Fact]
    public async Task ARememberedName_IsReadBeforeAnythingIsAskedOfTheServer()
    {
        TaskCompletionSource<IReadOnlyList<MemberNameEntry>> remembered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ILocalWorkspaceStore store = Substitute.For<ILocalWorkspaceStore>();
        _ = store.LoadMemberNamesAsync(Arg.Any<CancellationToken>()).Returns(remembered.Task);
        SessionHarness harness = new([], store: store);
        await using ConfiguredAsyncDisposable scope = harness.ConfigureAwait(true);
        TaskCompletionSource named = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Session.MemberNamesChanged += () => _ = named.TrySetResult();
        ConversationRoomItem row = new()
        {
            RoomId = s_room,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.Direct,
            PeerMemberId = s_lan,
            Title = s_standIn,
            LastActivityAtUtc = DateTimeOffset.UnixEpoch,
        };

        Assert.Equal(s_standIn, harness.Session.WithMemberName(row).Title);
        remembered.SetResult([new MemberNameEntry(s_lan, "Lan", IsErased: false)]);
        await named.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Equal("Lan", harness.Session.WithMemberName(row).Title);
        _ = await harness.Socket.Members.DidNotReceive().DirectoryPageAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task AMetadataPush_AndAReload_KeepTheName()
    {
        Scene scene = new();
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Lists(("Lan", s_lan));
        scene.Serves(Direct(s_room, s_lan));
        await scene.StartAsync().ConfigureAwait(true);
        await scene.UntilAsync(() => scene.Title(s_room) == "Lan").ConfigureAwait(true);
        await scene.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
        List<string> shown = [];
        scene.Vm.Room.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(scene.Vm.Room.ActiveRoomTitle))
            {
                shown.Add(scene.Vm.Room.ActiveRoomTitle);
            }
        };

        // The timer of the disappearing messages shows that the pushed row was applied.
        scene.Serves(Direct(s_room, s_lan) with { DisappearingSeconds = 60 });
        scene.Harness.PushRoomList(new ChatRoomListPush(s_room, RoomListChangeKind.MetadataUpdated, 1, 0));
        await scene.UntilAsync(() => scene.Vm.Room.RoomActions.DisappearingSeconds == 60).ConfigureAwait(true);
        scene.AssertOpen("Lan");
        Assert.Equal("Lan", scene.Title(s_room));

        await scene.Vm.SyncWorkspaceAsync().ConfigureAwait(true);
        scene.Ui.RunAll();
        scene.AssertOpen("Lan");
        Assert.Equal("Lan", scene.Title(s_room));
        Assert.DoesNotContain(s_standIn, shown);
    }

    [Fact]
    public async Task ADirectRoomTheServerNamed_KeepsThatName()
    {
        Scene scene = new();
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Lists(("Lan", s_lan), ("Minh", s_minh));
        scene.Serves(Direct(s_room, s_lan) with { Name = "Phòng riêng" }, Direct(s_second, s_minh));

        await scene.StartAsync().ConfigureAwait(true);
        await scene.UntilAsync(() => scene.Title(s_second) == "Minh").ConfigureAwait(true);

        Assert.Equal("Phòng riêng", scene.Title(s_room));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AChatOpenedFromHere_HasThePeersName(bool known)
    {
        Scene scene = new();
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        TaskCompletionSource<MemberSearchSnapshot> directory = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = scene.Harness.Socket.Members.DirectoryPageAsync().Returns(directory.Task);
        _ = scene.Harness.Socket.Rooms.OpenDirectRoomAsync(s_lan, Arg.Any<CancellationToken>())
            .Returns(new OpenRoomOutcome(OpStatus.Ok, s_room, 0));
        scene.Serves();
        await scene.StartAsync().ConfigureAwait(true);
        if (known)
        {
            directory.SetResult(NameDirectory.Page(OpStatus.Ok, [Member("Lan", s_lan)]));
            _ = await scene.Harness.Session.MemberDirectory.ResolveMemberNamesAsync([s_lan]).ConfigureAwait(true);
        }

        await scene.Vm.OpenDirectConversationWithMemberAsync(s_lan).ConfigureAwait(true);
        scene.Ui.RunAll();
        if (!known)
        {
            scene.AssertOpen(s_standIn);
            directory.SetResult(NameDirectory.Page(OpStatus.Ok, [Member("Lan", s_lan)]));
        }

        await scene.UntilAsync(() => scene.Title(s_room) == "Lan").ConfigureAwait(true);
        scene.AssertOpen("Lan");
    }

    private static MemberProfileSnapshot Profile(string name)
        => new(s_lan, name, string.Empty, string.Empty, string.Empty, default, 0, 0, 0, Guid.Empty, Guid.Empty);

    private static ChatRoomSummarySnapshot Direct(Guid room, Guid peer)
        => new(room, RoomKind.Direct, string.Empty, string.Empty, peer, 1, 2, RoomMemberRole.Member, 1, 0, 0, 0);

    // Friends, so the chats are in the main list and not in the strangers folder.
    private static FriendContactSnapshot Friend(Guid id) => new(id, string.Empty, string.Empty, Guid.Empty);

    private static OrganizationMemberSnapshot Member(string name, Guid id) => new(id, name, "member@example.test");

    private static ChatTimelinePush Push(Guid room, long seq, Guid sender)
    {
        ChatMessageSnapshot message = new(Guid.CreateVersion7(), room, seq, seq, sender, Guid.Empty, MessageKind.User, Guid.Empty, "noi dung", [], false, seq, 0, false);
        return new ChatTimelinePush(message);
    }

    private sealed class Scene : IAsyncDisposable
    {
        private readonly SemaphoreSlim _changed = new(0);
        private WorkspaceViewModel? _vm;

        public Scene(ILocalWorkspaceStore? store = null)
        {
            this.Harness = new SessionHarness([], store: store);
            _ = this.Harness.Socket.Contacts.SyncContactsAsync(Arg.Any<CancellationToken>())
                .Returns(new SyncContactsOutcome(OpStatus.Ok, true, [Friend(s_lan), Friend(s_minh)], [], [], []));
            _ = this.Harness.Socket.Rooms.ListRoomBoardItemsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns((OpStatus.Ok, (IReadOnlyList<RoomBoardItemSnapshot>)[]));
            _ = this.Harness.Socket.Rooms.ListMutualGroupsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns((OpStatus.Ok, (IReadOnlyList<MutualGroupSnapshot>)[]));
        }

        public SessionHarness Harness { get; }

        public QueuedUIDispatcher Ui { get; } = new();

        public List<string> Notified { get; } = [];

        public WorkspaceViewModel Vm => _vm!;

        public void Lists(params (string Name, Guid Id)[] members)
            => _ = this.Harness.Socket.Members.SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(NameDirectory.Page(OpStatus.Ok, [.. members.Select(static m => Member(m.Name, m.Id))]));

        public void Serves(params ChatRoomSummarySnapshot[] rooms)
            => _ = this.Harness.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>())
                .Returns(new SyncRoomsOutcome(OpStatus.Ok, rooms));

        public async Task StartAsync(bool compact = false)
        {
            // The view model subscribes first, so a change is queued for it before a waiter here wakes.
            _vm = new WorkspaceViewModel(
                this.Harness.Session,
                this.Ui,
                new LocalizationService(),
                new FakeFilePickerService(),
                onIncomingNotificationCandidate: message => this.Notified.Add(message.RoomTitle));
            _vm.Navigation.IsCompactLayout = compact;
            this.Harness.Session.MemberNamesChanged += () => _ = _changed.Release();
            this.Harness.Session.RoomPreferences.RoomPreferencesChanged += rooms => _ = _changed.Release();
            await _vm.InitializeAsync().ConfigureAwait(true);
            this.Ui.RunAll();
        }

        // A chat on screen whose peer neither the listing nor the lookup could name.
        public async Task OpenUnnamedAsync()
        {
            _ = this.Harness.Socket.Members.GetMemberProfileAsync(s_lan, Arg.Any<CancellationToken>())
                .Returns((OpStatus.Unavailable, null));
            this.Lists();
            this.Serves(Direct(s_room, s_lan));
            await this.StartAsync().ConfigureAwait(true);
            await this.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
            _ = await this.Harness.Session.MemberDirectory.ResolveMemberNamesAsync([s_lan]).ConfigureAwait(true);
            this.Ui.RunAll();
            this.AssertOpen(s_standIn);
            Assert.Equal(s_standIn, this.Title(s_room));
        }

        // The list row carries the title and the initials made from it.
        public string? Title(Guid room)
        {
            ConversationListItemViewModel? row = this.Vm.ConversationList.Conversations.SingleOrDefault(c => c.RoomId == room);
            if (row is not null)
            {
                Assert.Equal(VietnameseTextFolder.ExtractInitials(row.Title), row.AvatarInitials);
            }

            return row?.Title;
        }

        public async Task UntilAsync(Func<bool> reached)
        {
            while (true)
            {
                this.Ui.RunAll();
                if (reached())
                {
                    return;
                }

                Assert.True(await _changed.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true), "The expected state was not reached.");
            }
        }

        public void AssertOpen(string title)
        {
            Assert.Equal(title, this.Vm.Room.ActiveRoomTitle);
            Assert.Equal(VietnameseTextFolder.ExtractInitials(title), this.Vm.Room.ActiveRoomInitials);
        }

        public async ValueTask DisposeAsync()
        {
            if (_vm is not null)
            {
                await _vm.DisposeAsync().ConfigureAwait(true);
            }
            else
            {
                await this.Harness.DisposeAsync().ConfigureAwait(true);
            }

            _changed.Dispose();
        }
    }
}
