// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Shell.Services.Contacts;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>A looked-up name does not outlive the erasure of its member, on screen or on disk.</summary>
[SuppressMessage("Security", "CA5394:Do not use insecure randomness", Justification = "A seed makes the test repeatable.")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources; sessions, stores and view models are disposed via await using.")]
public sealed class MemberNameErasureTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000b001");
    private static readonly Guid s_lan = SessionHarness.Other;
    private static readonly Guid s_minh = Guid.Parse("01930000-0000-7000-8000-00000000b0b2");
    private static readonly string s_erased = new LocalizationService().Get("ErasedMemberName");
    private static readonly string s_quoted = new LocalizationService().Get("QuoteOriginalAuthorFallback");

    [Fact]
    public async Task SentMessage_Draft_AndKeptMessage_AreStoredWithoutTheQuotedName()
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        SessionHarness h = new([], store: store);
        await using ConfiguredAsyncDisposable scope = h.ConfigureAwait(true);
        _ = h.Socket.Messages.SendMessageAsync(default, default, default!, default, default, default, default, default)
            .ReturnsForAnyArgs(new SendMessageOutcome(OpStatus.Ok, Guid.CreateVersion7(), 2, 1_700_000_000_000));
        QuoteReplyPreview quote = new(Guid.CreateVersion7(), "Lan", "noi dung");
        Guid client = Guid.CreateVersion7();

        ChatMessageItem sent = await h.Session.SendMessageAsync(s_room, client, "tra loi", quote, false, [], false, []).ConfigureAwait(true);
        await h.Session.SaveDraftAsync(s_room, new RoomDraftState("nhap", quote, ComposerMode.PublicReply)).ConfigureAwait(true);
        await h.Session.SaveKeptMessageAsync(new KeptMessage(new OutgoingMessage(s_room, client, "cho gui") { Quote = quote }, sent, 1)).ConfigureAwait(true);

        Assert.Equal("Lan", sent.QuoteReply!.AuthorName);
        Assert.Equal(s_quoted, Assert.Single(await store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true)).QuoteReply!.AuthorName);
        Assert.Equal(s_quoted, (await store.LoadDraftsAsync().ConfigureAwait(true))[s_room].QuoteReply!.AuthorName);
        KeptMessage kept = Assert.Single(await store.LoadKeptMessagesAsync().ConfigureAwait(true));
        Assert.Equal((s_quoted, s_quoted), (kept.Message.Quote!.AuthorName, kept.Row.QuoteReply!.AuthorName));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MemberGoneFromTheListing_WithABlankOrMissingProfile_IsErasedOnScreenAndOnDisk(bool notFound)
    {
        LoggedWorkspaceStore store = await RememberingLanAsync().ConfigureAwait(true);
        SessionHarness h = new([], store: store);
        ListingWithoutLan(h);
        _ = h.Socket.Members.GetMemberProfileAsync(s_lan, Arg.Any<CancellationToken>())
            .Returns(notFound ? (OpStatus.NotFound, null) : (OpStatus.Ok, Profile(string.Empty)));
        ChatMessageItem shown = Assert.Single(await h.Session.LoadCachedMessagesAsync(s_room).ConfigureAwait(true));

        _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
        await Until(() => h.Session.WithMemberName(shown).SenderName == s_erased).ConfigureAwait(true);
        await h.DisposeAsync().ConfigureAwait(true);

        Assert.Equal(
            new MemberNameEntry(s_lan, string.Empty, true),
            (await store.LoadMemberNamesAsync().ConfigureAwait(true)).Single(e => e.MemberId == s_lan));
        Assert.Equal(string.Empty, Assert.Single(await store.LoadMembersAsync(s_room).ConfigureAwait(true)).DisplayName);
    }

    [Theory]
    [InlineData(OpStatus.Forbidden)]
    [InlineData(OpStatus.RateLimited)]
    [InlineData(OpStatus.Unavailable)]
    public async Task ARefusedProfile_ProvesNothing_AndEndsTheLookups(OpStatus status)
    {
        Fixture f = new(remembered: 3);
        _ = f.Socket.Members.GetMemberProfileAsync(default, default).ReturnsForAnyArgs((status, null));

        await f.RefreshAsync().ConfigureAwait(true);

        _ = Assert.Single(f.Asked());
        Assert.Equal(3, f.Ids.Count(id => f.Service.Find(id) is { Name: not null, IsErased: false }));
    }

    [Fact]
    public async Task ResolvedNames_ShowAnErasedMemberByThePlaceholder()
    {
        Fixture f = new(remembered: 1);
        _ = f.Socket.Members.GetMemberProfileAsync(default, default).ReturnsForAnyArgs((OpStatus.NotFound, null));
        await f.RefreshAsync().ConfigureAwait(true);

        IReadOnlyDictionary<Guid, string> names = await f.Service.ResolveMemberNamesAsync(f.Ids).ConfigureAwait(true);

        Assert.Equal(s_erased, names[f.Ids[0]]);
    }

    [Fact]
    public async Task ATimeOut_ProvesNothing()
    {
        Fixture f = new(remembered: 1);
        _ = f.Socket.Members.GetMemberProfileAsync(default, default).ThrowsAsyncForAnyArgs(new TimeoutException());

        await f.RefreshAsync().ConfigureAwait(true);

        Assert.False(f.Service.Find(f.Ids[0]).IsErased);
    }

    [Fact]
    public async Task Lookups_AreAFewPerRefresh_AndEveryMemberGetsATurn()
    {
        Fixture f = new(remembered: 13);
        _ = f.Socket.Members.GetMemberProfileAsync(default, default).ReturnsForAnyArgs((OpStatus.Ok, Profile("Con day")));

        await f.RefreshAsync().ConfigureAwait(true);
        Guid[] first = f.Asked();
        f.Socket.Members.ClearReceivedCalls();
        await f.RefreshAsync().ConfigureAwait(true);

        // Seven of a refresh's ten lookups may re-check named members; the rest are kept for members without a name.
        Assert.Equal(7, first.Length);
        Assert.Equal(7, f.Asked().Length);
        Assert.Equal(f.Ids.Order(), first.Concat(f.Asked().Take(6)).Order());
    }

    [Fact]
    public async Task Lookups_OfAnAppStartedAgainEachTime_ReachEveryMember()
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        Guid[] ids = [.. Enumerable.Range(1, 40).Select(static i => Guid.Parse($"01930000-0000-7000-8000-0000000002{i:x2}"))];
        await store.SaveMemberNamesAsync([.. ids.Select(static id => new MemberNameEntry(id, "Ten", false))]).ConfigureAwait(true);
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.Members.DirectoryPageAsync()
            .Returns(NameDirectory.Page((OpStatus.Ok, [])));
        _ = socket.Members.GetMemberProfileAsync(default, default).ReturnsForAnyArgs((OpStatus.Ok, Profile("Ten")));
        HashSet<Guid> asked = [];
        Random random = new(460);

        // Seven of them can be asked per round, so six rounds would do in turn; drawn at random it takes many more.
        for (int round = 0; round < 80 && asked.Count < ids.Length; round++)
        {
            MemberDirectoryService started = new(socket.Members, new FakeWorkspaceSessionState(), new LocalizationService(), store, random);
            await started.HydrateAsync().ConfigureAwait(true);
            started.Refresh();
            await started.IdleAsync().ConfigureAwait(true);
            asked.UnionWith(socket.Members.ReceivedCalls()
                .Where(static c => c.GetMethodInfo().Name == nameof(IMemberSocketClient.GetMemberProfileAsync))
                .Select(static c => (Guid)c.GetArguments()[0]!));
        }

        Assert.Equal(ids.Order(), asked.Order());
    }

    [Fact]
    public async Task UnlistedSender_WhoLeft_IsNamedFromTheProfile()
    {
        SessionHarness h = new([]);
        await using ConfiguredAsyncDisposable scope = h.ConfigureAwait(true);
        ListingWithoutLan(h);
        _ = h.Socket.Members.GetMemberProfileAsync(s_lan, Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, Profile("Lan")));
        _ = h.Socket.Messages.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default, default)
            .ReturnsForAnyArgs((OpStatus.Ok, (IReadOnlyList<ChatMessageSnapshot>)
            [
                new(Guid.CreateVersion7(), s_room, 1, 1, s_lan, Guid.Empty, Nx.Contracts.Chat.Messages.MessageKind.User, Guid.Empty, "noi dung", [], false, 1, 0, false),
            ]));

        Assert.Equal("Lan", Assert.Single((await h.Session.Search.SearchRoomMessagesAsync(s_room, "noi").ConfigureAwait(true)).Messages).SenderName);
    }

    [Fact]
    public async Task ALateListingAndALateProfile_WithTheOldName_ChangeNothingAfterTheErasure()
    {
        Fixture f = new(remembered: 1);
        Guid gone = f.Ids[0];
        TaskCompletionSource<(OpStatus, MemberProfileSnapshot?)> profile = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = f.Socket.Members.GetMemberProfileAsync(default, default).ReturnsForAnyArgs(profile.Task);
        f.Service.Refresh();
        await Until(() => f.Asked().Length == 1).ConfigureAwait(true);
        TaskCompletionSource<MemberSearchSnapshot> listing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = f.Socket.Members.DirectoryPageAsync().Returns(listing.Task);
        f.Service.Refresh();

        f.Service.Erase(gone);
        listing.SetResult(NameDirectory.Page((OpStatus.Ok, [new OrganizationMemberSnapshot(gone, "Ten cu", "a@example.test")])));
        profile.SetResult((OpStatus.Ok, Profile("Ten cu")));
        await f.Service.IdleAsync().ConfigureAwait(true);

        Assert.Equal((null, true), f.Service.Find(gone));
        Assert.DoesNotContain("Ten cu", f.Service.CachedNames().Values);
    }

    [Fact]
    public async Task ARequestRunningOnThisConnection_IsJoined_AndOneFromBeforeAReconnectIsNotUsed()
    {
        Fixture f = new(remembered: 0);
        TaskCompletionSource<MemberSearchSnapshot> old = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = f.Socket.Members.DirectoryPageAsync().Returns(old.Task);
        f.Service.RequestName(s_lan);
        f.Service.Refresh();
        await Until(() => f.Listings() == 1).ConfigureAwait(true);

        f.Service.ConnectionLost();
        _ = f.Socket.Members.DirectoryPageAsync()
            .Returns(NameDirectory.Page((OpStatus.Ok, [new(s_lan, "Ten moi", "a@example.test")])));
        f.Service.Refresh();
        await Until(() => f.Service.Find(s_lan).Name == "Ten moi").ConfigureAwait(true);
        old.SetResult(NameDirectory.Page((OpStatus.Ok, [new OrganizationMemberSnapshot(s_lan, "Ten cu", "a@example.test")])));
        await Task.Delay(100).ConfigureAwait(true);

        Assert.Equal(2, f.Listings());
        Assert.Equal("Ten moi", f.Service.Find(s_lan).Name);
    }

    [Fact]
    public async Task CachedFetchedAndOpenMemberLists_ShowTheErasedLabel()
    {
        LoggedWorkspaceStore store = await RememberingLanAsync().ConfigureAwait(true);
        SessionHarness h = new([], store: store);
        ListingWithoutLan(h);
        TaskCompletionSource<(OpStatus, MemberProfileSnapshot?)> profile = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = h.Socket.Members.GetMemberProfileAsync(s_lan, Arg.Any<CancellationToken>()).Returns(profile.Task);
        _ = h.Socket.Rooms.ListRoomMembersAsync(s_room, Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, [new RoomMemberSnapshot(s_lan, "Lan", RoomMemberRole.Member, Guid.Empty)]));
        Online(h);
        QueuedUIDispatcher ui = new();
        WorkspaceViewModel vm = ViewModel(h.Session, ui);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await vm.InitializeAsync().ConfigureAwait(true);
        ui.RunAll();
        _ = await vm.Room.RoomMembers.ReloadAndCountAsync().ConfigureAwait(true);
        ui.RunAll();
        Assert.Equal("Lan", Assert.Single(vm.Room.RoomMembers.Entries).DisplayName);

        profile.SetResult((OpStatus.Ok, Profile(string.Empty)));
        await Until(() =>
        {
            ui.RunAll();
            return vm.Room.RoomMembers.Entries is [{ } only] && only.DisplayName == s_erased;
        }).ConfigureAwait(true);

        Assert.Equal(s_erased, Assert.Single(await h.Session.LoadCachedMembersAsync(s_room).ConfigureAwait(true)).DisplayName);
    }

    [Fact]
    public async Task ComposerQuoteAndSharedMedia_FollowTheName()
    {
        LoggedWorkspaceStore store = await RememberingLanAsync(remember: false).ConfigureAwait(true);
        SessionHarness h = new([], store: store);
        TaskCompletionSource<MemberSearchSnapshot> directory = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = h.Socket.Members.DirectoryPageAsync().Returns(directory.Task);
        Online(h);
        QueuedUIDispatcher ui = new();
        WorkspaceViewModel vm = ViewModel(h.Session, ui);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await vm.InitializeAsync().ConfigureAwait(true);
        ui.RunAll();
        MessageEntryViewModel row = vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();
        row.ReplyCommand.Execute(null);
        vm.MessageTimeline.SharedMedia.Rebuild(s_room);
        Assert.NotEqual("Lan", vm.MessageComposer.QuoteReplyAuthor);

        directory.SetResult(NameDirectory.Page((OpStatus.Ok, [new OrganizationMemberSnapshot(s_lan, "Lan", "lan@example.test")])));
        await Until(() =>
        {
            ui.RunAll();
            return vm.MessageComposer.QuoteReplyAuthor == "Lan";
        }).ConfigureAwait(true);

        Assert.Equal("Lan", Assert.Single(vm.MessageTimeline.SharedMedia.PhotosVideos.Concat(vm.MessageTimeline.SharedMedia.Files)).SenderName);
    }

    [Fact]
    public async Task Disk_SavingAnErasure_TakesTheNameOutOfEveryStoredRow()
    {
        string dir = Path.Combine(Path.GetTempPath(), "nx-er-" + Guid.NewGuid().ToString("N"));
        LocalWorkspaceStore store = await LocalWorkspaceStore.OpenOnDiskAsync("0123456789abcdef", Path.Combine(dir, "store-1"), TimeProvider.System).ConfigureAwait(true);
        try
        {
            await using ConfiguredAsyncDisposable scope = store.ConfigureAwait(true);
            ConversationRoomItem direct = new() { RoomId = s_room, Section = WorkspaceSection.InternalChat, Kind = ConversationKind.Direct, Title = "Lan", PeerMemberId = s_lan };
            ConversationRoomItem assigned = new() { RoomId = s_minh, Section = WorkspaceSection.Omnichannel, Kind = ConversationKind.ExternalCustomer, Title = "Khach", AssigneeMemberIds = [s_lan], AssigneeName = "Lan" };
            await store.UpsertRoomAsync(direct).ConfigureAwait(true);
            await store.UpsertRoomAsync(assigned).ConfigureAwait(true);
            await store.ReplaceMembersAsync(s_room, [Member(s_lan, "Lan")]).ConfigureAwait(true);
            await store.ReplaceMembersAsync(s_minh, [Member(s_lan, "Lan"), Member(s_minh, "Minh")]).ConfigureAwait(true);
            await store.UpsertMessagesAsync(s_minh, [new StoredMessage(Message(s_minh, "Lan"), 1)]).ConfigureAwait(true);

            await store.SaveMemberNamesAsync([new MemberNameEntry(s_lan, string.Empty, true)]).ConfigureAwait(true);

            // A later, older answer does not bring it back.
            await store.SaveMemberNamesAsync([new MemberNameEntry(s_lan, "Lan", false)]).ConfigureAwait(true);
            await store.ReplaceMembersAsync(s_room, [Member(s_lan, "Lan")]).ConfigureAwait(true);

            Assert.True(Assert.Single(await store.LoadMemberNamesAsync().ConfigureAwait(true)).IsErased);
            Assert.Equal([string.Empty], (await store.LoadMembersAsync(s_room).ConfigureAwait(true)).Select(static m => m.DisplayName));
            Assert.Equal([string.Empty, "Minh"], (await store.LoadMembersAsync(s_minh).ConfigureAwait(true)).Select(static m => m.DisplayName));
            Assert.Equal(string.Empty, Assert.Single(await store.LoadMessagesAsync(s_minh, 10).ConfigureAwait(true)).SenderName);
            IReadOnlyList<ConversationRoomItem> rooms = await store.LoadRoomsAsync().ConfigureAwait(true);
            Assert.Equal(string.Empty, rooms.Single(r => r.RoomId == s_room).Title);
            Assert.Equal(string.Empty, rooms.Single(r => r.RoomId == s_minh).AssigneeName);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // The server knows the one room, with nothing new in it.
    private static void Online(SessionHarness h)
    {
        _ = h.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(
            OpStatus.Ok,
            [new ChatRoomSummarySnapshot(s_room, RoomKind.PrivateChannel, "phong", string.Empty, Guid.Empty, 1, 2, RoomMemberRole.Member, 1, 0, 0, 0)]));
        _ = h.Socket.Messages.SyncRoomAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new SyncRoomOutcome(OpStatus.Ok, false, []));
    }

    private static async Task Until(Func<bool> reached)
    {
        for (int i = 0; i < 1000 && !reached(); i++)
        {
            await Task.Delay(10).ConfigureAwait(true);
        }

        Assert.True(reached());
    }

    // A room with one stored message of Lan that carries a file, and its cached member list.
    private static async Task<LoggedWorkspaceStore> RememberingLanAsync(bool remember = true)
    {
        LoggedWorkspaceStore store = new() { OutlivesSessions = true };
        await store.UpsertRoomAsync(new ConversationRoomItem
        {
            RoomId = s_room,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PrivateChannel,
            Title = "phong",
            LastActivityAtUtc = DateTimeOffset.UnixEpoch,
        }).ConfigureAwait(false);
        await store.UpsertMessagesAsync(s_room, [new StoredMessage(Message(s_room, "Dong nghiep"), 1)]).ConfigureAwait(false);
        if (remember)
        {
            await store.ReplaceMembersAsync(s_room, [Member(s_lan, "Lan")]).ConfigureAwait(false);
            await store.SaveMemberNamesAsync([new MemberNameEntry(s_lan, "Lan", false)]).ConfigureAwait(false);
        }

        return store;
    }

    private static ChatMessageItem Message(Guid room, string sender)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = room,
            RoomSeq = 1,
            SenderId = s_lan,
            SenderName = sender,
            Body = "noi dung",
            Attachment = new ChatAttachmentPreview { ObjectId = Guid.CreateVersion7(), FileName = "a.txt", FileSizeLabel = "1 B", PreviewTitle = "a.txt", PreviewSummary = string.Empty },
            CreatedAtUtc = DateTimeOffset.UnixEpoch,
        };

    private static ConversationMemberItem Member(Guid id, string name)
        => new() { MemberId = id, DisplayName = name };

    private static MemberProfileSnapshot Profile(string name)
        => new(s_lan, name, string.Empty, string.Empty, string.Empty, default, 0, 0, 0, Guid.Empty, Guid.Empty);

    private static void ListingWithoutLan(SessionHarness h)
        => _ = h.Socket.Members.DirectoryPageAsync()
            .Returns(NameDirectory.Page((OpStatus.Ok, [new(s_minh, "Minh", "minh@example.test")])));

    private static WorkspaceViewModel ViewModel(IWorkspaceSession session, QueuedUIDispatcher ui)
        => new(session, ui, new LocalizationService(), new FakeFilePickerService());

    private sealed class Fixture
    {
        private int _names;

        public Fixture(int remembered)
        {
            this.Socket = Substitute.For<ISocketSession>();
            this.Service = new MemberDirectoryService(this.Socket.Members, new FakeWorkspaceSessionState(), new LocalizationService());
            this.Ids = [.. Enumerable.Range(1, remembered).Select(static i => Guid.Parse($"01930000-0000-7000-8000-0000000001{i:x2}"))];
            this.Service.Learn([.. this.Ids.Select(id => Member(id, "Ten " + ++_names))]);
            _ = this.Socket.Members.DirectoryPageAsync()
                .Returns(NameDirectory.Page((OpStatus.Ok, [])));
        }

        public ISocketSession Socket { get; }

        public MemberDirectoryService Service { get; }

        public Guid[] Ids { get; }

        public Guid[] Asked()
            => [.. this.Socket.Members.ReceivedCalls()
                .Where(static c => c.GetMethodInfo().Name == nameof(IMemberSocketClient.GetMemberProfileAsync))
                .Select(static c => (Guid)c.GetArguments()[0]!)];

        public int Listings()
            => this.Socket.Members.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(IMemberSocketClient.SearchOrganizationMembersAsync) && c.GetArguments()[1] is MemberSearchSnapshot.MaxPageSize);

        // A refresh and the lookups it starts.
        public async Task RefreshAsync()
        {
            this.Service.Refresh();
            await this.Service.IdleAsync().ConfigureAwait(false);
        }
    }
}
