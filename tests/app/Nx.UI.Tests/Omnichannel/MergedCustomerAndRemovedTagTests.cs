// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Chat.Contacts;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>
/// The workspace over the real session services: a pushed tag list is the truth, and a phone belongs to a contact, so
/// a conversation that a merge moved to another contact holds none until the server answered for that contact.
/// </summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; workspaces are disposed via await using.")]
public sealed class MergedCustomerAndRemovedTagTests
{
    private const string OldPhone = "0900000001";
    private const string NewPhone = "0900000003";

    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000f501");
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000f201");
    private static readonly Guid s_elsewhere = Guid.Parse("01930000-0000-7000-8000-00000000f202");
    private static readonly Guid s_old = Guid.Parse("01930000-0000-7000-8000-00000000f301");
    private static readonly Guid s_new = Guid.Parse("01930000-0000-7000-8000-00000000f302");
    private static readonly Guid s_third = Guid.Parse("01930000-0000-7000-8000-00000000f303");
    private static readonly Guid s_vip = Guid.Parse("01930000-0000-7000-8000-00000000f401");
    private static readonly Guid s_late = Guid.Parse("01930000-0000-7000-8000-00000000f402");

    [Fact]
    public async Task LastTagRemovedByAnotherAgent_IsGoneEverywhere_AndIsNotSentAgain()
    {
        Inbox first = await Inbox.OpenAsync(tags: [s_vip]).ConfigureAwait(true);
        Inbox second = await Inbox.OpenAsync(tags: [s_vip]).ConfigureAwait(true);
        await using (first.Vm.ConfigureAwait(true))
        await using (second.Vm.ConfigureAwait(true))
        {
            Assert.True(second.Toggle(s_vip).IsAssigned);

            await first.Toggle(s_vip).ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            IReadOnlyList<Guid> kept = Assert.Single(first.SentTags);
            Assert.Empty(kept);
            first.PushConversation(s_old, [.. kept]);
            second.PushConversation(s_old, [.. kept]);

            Assert.DoesNotContain(s_room, second.Vm.ConversationList.OmnichannelLabels.Items.Single(l => l.LabelId == s_vip).RoomIds);
            Assert.False(second.Toggle(s_vip).IsAssigned);
            Assert.Empty((await second.StoredAsync().ConfigureAwait(true)).ChannelTagIds);

            await second.Toggle(s_late).ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal([s_late], Assert.Single(second.SentTags));
        }
    }

    [Theory]
    [InlineData(NewPhone)]
    [InlineData("")]
    public async Task MergePushed_ToTheOpenConversation_ShowsAndSavesTheContactThatStays(string stays)
    {
        Inbox h = await Inbox.OpenAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.Equal(OldPhone, h.Info.DetailsCustomerHandle);
            h.Info.BeginEditCustomerInfoCommand.Execute(null);
            h.Info.EditCustomerNameInput = "Lan Anh";
            h.Hold = true;

            // The server's order: the contact first, which no room of this device names yet.
            h.PushContact(s_new, stays);
            h.PushConversation(s_new);

            Assert.Equal(string.Empty, h.Info.DetailsCustomerHandle);
            Assert.Equal(string.Empty, h.Info.EditCustomerHandleInput);
            Assert.Equal(string.Empty, (await h.StoredAsync().ConfigureAwait(true)).CustomerHandle);
            Assert.False(h.Info.SaveCustomerInfoCommand.CanExecute(null));
            Assert.False(h.Info.HasCustomerDetailsLoadFailed);

            h.Answer(s_new, stays);
            await LoadedAsync(h, stays).ConfigureAwait(true);
            Assert.Equal(stays, h.Info.DetailsCustomerHandle);
            Assert.Equal("Lan Anh", h.Info.EditCustomerNameInput);

            await h.Info.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal((s_new, "Lan Anh", stays), Assert.Single(h.Saved));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MergeSeenByAListSync_WithThePanelOpen_ReadsTheDetailsAgain(bool reconnect)
    {
        Inbox h = await Inbox.OpenAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Info.BeginEditCustomerInfoCommand.Execute(null);
            h.Hold = true;
            h.ListedContact = s_new;

            // A reload that a change of the contacts asks for does not open the conversation again.
            Task sync = reconnect ? h.Vm.SyncWorkspaceAsync() : Task.CompletedTask;
            if (!reconnect)
            {
                h.PushContactsChanged();
            }

            await Until(() => h.Asked(s_new)).ConfigureAwait(true);
            Assert.Equal(string.Empty, h.Info.DetailsCustomerHandle);
            Assert.Equal(string.Empty, h.Info.EditCustomerHandleInput);
            Assert.False(h.Info.SaveCustomerInfoCommand.CanExecute(null));

            h.Hold = false;
            h.Phones[s_new] = NewPhone;
            h.Answer(s_new, NewPhone);
            await sync.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
            await LoadedAsync(h, NewPhone).ConfigureAwait(true);

            await h.Info.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal((s_new, "Khách", NewPhone), Assert.Single(h.Saved));
        }
    }

    [Fact]
    public async Task MergeSeenByAListSync_WithThePanelClosed_HoldsNoPhoneUntilItWasRead()
    {
        Inbox h = await Inbox.OpenAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.SelectRoomAsync(s_elsewhere).ConfigureAwait(true);
            h.ListedContact = s_new;
            await h.Vm.SyncWorkspaceAsync().ConfigureAwait(true);
            Assert.Equal(string.Empty, (await h.StoredAsync().ConfigureAwait(true)).CustomerHandle);

            h.Hold = true;
            Task open = h.Vm.SelectRoomAsync(s_room);
            await Until(() => h.Asked(s_new)).ConfigureAwait(true);
            h.Info.BeginEditCustomerInfoCommand.Execute(null);
            Assert.Equal(string.Empty, h.Info.EditCustomerHandleInput);
            Assert.False(h.Info.SaveCustomerInfoCommand.CanExecute(null));

            h.Answer(s_new, NewPhone);
            await open.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
            Assert.Equal(NewPhone, h.Info.EditCustomerHandleInput);
        }
    }

    [Fact]
    public async Task MergeFirstSeenByTheListAfterAStart_TakesTheStoredPhoneOffThePanel()
    {
        InMemoryLocalWorkspaceStore store = new("0123456789abcdef");
        await store.UpsertRoomAsync(new ConversationRoomItem
        {
            RoomId = s_room,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            Title = "Khách",
            ChannelContactId = s_old,
            CustomerHandle = OldPhone,
        }).ConfigureAwait(true);
        Inbox h = Inbox.Create(store, tags: []);
        h.ListedContact = s_new;
        h.Hold = true;
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            // The stored list opens its conversation first; the server's list then says another contact.
            Task start = h.Vm.InitializeAsync();
            await Until(() => h.Asked(s_new)).ConfigureAwait(true);

            Assert.Equal(s_room, h.Vm.Room.ActiveRoomId);
            Assert.Equal(string.Empty, h.Info.DetailsCustomerHandle);
            h.Answer(s_new, NewPhone);
            await start.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
            Assert.Equal(NewPhone, h.Info.DetailsCustomerHandle);
        }
    }

    [Fact]
    public async Task LateAnswerForTheOldContact_AndAFailedReadForTheNewOne_LeaveSavingBlocked()
    {
        Inbox h = await Inbox.OpenAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Hold = true;
            Task open = h.Vm.SelectRoomAsync(s_room);
            h.Info.BeginEditCustomerInfoCommand.Execute(null);
            Task retry = h.Info.RetryCustomerDetailsCommand.ExecuteAsync(null);
            h.PushConversation(s_new);
            await Until(() => h.Asked(s_new)).ConfigureAwait(true);

            h.Answer(s_old, OldPhone);
            await retry.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
            await open.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
            Assert.Equal(string.Empty, h.Info.DetailsCustomerHandle);
            Assert.False(h.Info.SaveCustomerInfoCommand.CanExecute(null));
            Assert.False(h.Info.HasCustomerDetailsLoadFailed);

            h.Fail(s_new);
            await Until(() => h.Info.HasCustomerDetailsLoadFailed).ConfigureAwait(true);
            Assert.False(h.Info.SaveCustomerInfoCommand.CanExecute(null));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveAnsweredWithConflict_SaysSoAndShowsTheCustomerThatStays(bool readFails)
    {
        Inbox h = await Inbox.OpenAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Info.BeginEditCustomerInfoCommand.Execute(null);
            h.Info.EditCustomerNameInput = "Typed name";
            h.Info.EditCustomerHandleInput = "0900000009";
            h.UpdateAnswer = Task.FromResult(OpStatus.Conflict);
            h.MergedInto[s_old] = s_new;
            h.Names[s_new] = "Lan Stays";
            h.ReadsFail = readFails;

            await h.Info.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(new LocalizationService().OmnichannelErrorContactMerged, h.Info.ContactErrorText);
            Assert.True(h.Info.IsEditingCustomerInfo);
            if (readFails)
            {
                // The read after the refusal brought nothing; the push that comes later does what it would have done.
                Assert.Equal(("Khách", OldPhone), (h.Info.EditCustomerNameInput, h.Info.EditCustomerHandleInput));
                h.ReadsFail = false;
                h.PushContact(s_new, NewPhone);
                h.PushConversation(s_new, "Lan Stays");
            }

            Assert.Equal(("Lan Stays", NewPhone), (h.Info.EditCustomerNameInput, h.Info.EditCustomerHandleInput));
            Assert.Equal(("Lan Stays", NewPhone), (h.Vm.Room.ActiveRoomTitle, h.Info.DetailsCustomerHandle));
            ConversationRoomItem stored = await h.StoredAsync().ConfigureAwait(true);
            Assert.Equal((s_new, "Lan Stays"), (stored.ChannelContactId, stored.Title));
            // What was typed was sent once, for the contact it was typed for.
            Assert.Equal((s_old, "Typed name", "0900000009"), Assert.Single(h.Saved));

            h.UpdateAnswer = Task.FromResult(OpStatus.Ok);
            await h.Info.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal((s_new, "Lan Stays", NewPhone), h.Saved[^1]);
        }
    }

    [Fact]
    public async Task SaveRefusedForAnotherReason_KeepsWhatWasTyped()
    {
        Inbox h = await Inbox.OpenAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Info.BeginEditCustomerInfoCommand.Execute(null);
            h.Info.EditCustomerNameInput = "Typed name";
            h.UpdateAnswer = Task.FromResult(OpStatus.RateLimited);

            await h.Info.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal("Typed name", h.Info.EditCustomerNameInput);
        }
    }

    [Fact]
    public async Task CopiedMark_EndsWhenTheConversationMovesToAnotherContact()
    {
        Inbox h = await Inbox.OpenAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Info.CopyCustomerHandleCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(h.Info.IsCustomerHandleCopied);

            h.PushConversation(s_new);

            Assert.False(h.Info.IsCustomerHandleCopied);
        }
    }

    [Fact]
    public async Task RequestOfTheOldContactStillOut_DoesNotHideThatTheNewOnesFailed()
    {
        Inbox h = await Inbox.OpenAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Hold = true;
            Task open = h.Vm.SelectRoomAsync(s_room);
            await Until(() => h.Asked(s_old)).ConfigureAwait(true);
            h.Hold = false;
            h.ReadsFail = true;

            h.PushConversation(s_new);

            Assert.True(h.Info.HasCustomerDetailsLoadFailed);
            h.Answer(s_old, OldPhone);
            await open.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task PushThatKeepsTheContact_ReadsNothingAgain_AndKeepsThePhone()
    {
        Inbox h = await Inbox.OpenAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            int reads = h.Reads;
            h.PushConversation(s_old);
            // A list reload that does not open the conversation again.
            h.PushContactsChanged();

            Assert.Equal(reads, h.Reads);
            Assert.Equal(OldPhone, h.Info.DetailsCustomerHandle);
            h.Info.BeginEditCustomerInfoCommand.Execute(null);
            Assert.True(h.Info.SaveCustomerInfoCommand.CanExecute(null));
        }
    }

    [Fact]
    public async Task SessionService_DropsALateAnswer_AndASaveDoesNotWriteOverTheContactThatStays()
    {
        Inbox h = Inbox.Create(new InMemoryLocalWorkspaceStore("0123456789abcdef"), tags: []);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.PushConversation(s_old);
            h.Hold = true;
            Task<(OpStatus Status, string Phone)> load = h.Session.LoadOmnichannelContactAsync(s_room);
            TaskCompletionSource<OpStatus> saved = new();
            h.UpdateAnswer = saved.Task;
            Task<OpStatus> save = h.Session.UpdateOmnichannelCustomerInfoAsync(s_room, "Lan Anh", OldPhone);
            h.PushConversation(s_new);

            h.Answer(s_old, OldPhone);
            saved.SetResult(OpStatus.Ok);
            (OpStatus status, string phone) = await load.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
            _ = await save.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            Assert.Equal((OpStatus.Conflict, string.Empty), (status, phone));
            ConversationRoomItem stored = await h.StoredAsync().ConfigureAwait(true);
            Assert.Equal((s_new, string.Empty, "Khách"), (stored.ChannelContactId, stored.CustomerHandle, stored.ContactName));
        }
    }

    // The editor can be saved a few statements before the loaded phone is in place. In the client those run on the one UI
    // thread with no await between them; here they run beside the test, so the input, filled last, is waited for too.
    private static Task LoadedAsync(Inbox h, string phone)
        => Until(() => h.Info.SaveCustomerInfoCommand.CanExecute(null) && h.Info.EditCustomerHandleInput == phone);

    private static async Task Until(Func<bool> done)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        while (!done())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(5), limit.Token).ConfigureAwait(true);
        }
    }

    // One device: the workspace, the real session and a socket that answers as the server would.
    private sealed class Inbox
    {
        private readonly Dictionary<Guid, List<TaskCompletionSource<GetChannelContactOutcome>>> _held = [];
        private Action<ConversationSnapshot>? _conversation;
        private Action<ChannelContactSnapshot>? _contact;
        private Action<ContactsChangedPush>? _contacts;
        private Guid[] _tags = [];

        public WorkspaceViewModel Vm { get; private set; } = null!;

        public SocketWorkspaceSession Session { get; private set; } = null!;

        public CustomerInfoViewModel Info => this.Vm.CustomerInfo;

        public Guid ListedContact { get; set; } = s_old;

        public bool Hold { get; set; }

        public int Reads { get; private set; }

        public Task<OpStatus> UpdateAnswer { get; set; } = Task.FromResult(OpStatus.Ok);

        // Contacts that a read leads away from, and names other than the usual one.
        public Dictionary<Guid, Guid> MergedInto { get; } = [];

        public Dictionary<Guid, string> Names { get; } = [];

        public bool ReadsFail { get; set; }

        public Dictionary<Guid, string> Phones { get; } = new() { [s_old] = OldPhone, [s_new] = NewPhone };

        public List<(Guid Contact, string Name, string Phone)> Saved { get; } = [];

        public List<IReadOnlyList<Guid>> SentTags { get; } = [];

        public static async Task<Inbox> OpenAsync(Guid[]? tags = null)
        {
            Inbox h = Create(new InMemoryLocalWorkspaceStore("0123456789abcdef"), tags ?? []);
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            await h.Vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            await h.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
            return h;
        }

        public static Inbox Create(InMemoryLocalWorkspaceStore store, Guid[] tags)
        {
            Inbox h = new() { _tags = tags };
            ISocketSession socket = Substitute.For<ISocketSession>();
            _ = socket.Messages.SubscribeRoomTimeline(Arg.Any<Action<ChatTimelinePush>>()).Returns(Substitute.For<IDisposable>());
            _ = socket.Rooms.SubscribeRoomListChanges(Arg.Any<Action<ChatRoomListPush>>()).Returns(Substitute.For<IDisposable>());
            _ = socket.Labels.SubscribeConversationLabelsChanged(Arg.Any<Action<IReadOnlyList<ConversationLabelSnapshot>>>()).Returns(Substitute.For<IDisposable>());
            _ = socket.Contacts.SubscribeContactsChanged(Arg.Do<Action<ContactsChangedPush>>(cb => h._contacts = cb)).Returns(Substitute.For<IDisposable>());
            _ = socket.ChannelMessages.SubscribeChannelMessages(Arg.Any<Action<ChannelMessageSnapshot>>()).Returns(Substitute.For<IDisposable>());
            _ = socket.Conversations.SubscribeConversationChanges(Arg.Do<Action<ConversationSnapshot>>(cb => h._conversation = cb)).Returns(Substitute.For<IDisposable>());
            _ = socket.ChannelContacts.SubscribeChannelContactChanged(Arg.Do<Action<ChannelContactSnapshot>>(cb => h._contact = cb)).Returns(Substitute.For<IDisposable>());
            _ = socket.Rooms.ListRoomMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns((OpStatus.Ok, (IReadOnlyList<RoomMemberSnapshot>)[]));
            _ = socket.Rooms.ListRoomBoardItemsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns((OpStatus.Ok, (IReadOnlyList<RoomBoardItemSnapshot>)[]));
            _ = socket.ChannelMessages.SyncConversationAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(call => new SyncConversationOutcome(OpStatus.Ok, call.Arg<Guid>(), false, 0, []));
            _ = socket.Members.DirectoryPageAsync().Returns(NameDirectory.Page((OpStatus.Ok, [])));
            _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(OpStatus.Ok, []));
            _ = socket.Contacts.SyncContactsAsync(Arg.Any<CancellationToken>()).Returns(new SyncContactsOutcome(OpStatus.Ok, true, [], [], [], []));
            _ = socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(OpStatus.Ok, []));
            _ = socket.Tags.ListTagsAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(new ListTagsOutcome(
                OpStatus.Ok,
                [new TagSnapshot(s_vip, "VIP", 0xFFE53935, 0, false), new TagSnapshot(s_late, "Sau", 0xFF1E88E5, 1, false)]));
            _ = socket.Tags.SetConversationTagsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    h.SentTags.Add(call.Arg<IReadOnlyList<Guid>>());
                    return Task.FromResult(OpStatus.Ok);
                });
            _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult(new SyncConversationsOutcome(
                    OpStatus.Ok,
                    [Snapshot(s_room, h.ListedContact, h._tags), Snapshot(s_elsewhere, s_third, [])])));
            _ = socket.ChannelContacts.GetChannelContactAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(call => h.ReadAsync(call.Arg<Guid>()));
            _ = socket.ChannelContacts.UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    h.Saved.Add((call.ArgAt<Guid>(0), call.ArgAt<string>(1), call.ArgAt<string>(2)));
                    return h.UpdateAnswer;
                });

            h.Session = new SocketWorkspaceSession(
                new ServerAccountDescriptor
                {
                    ScopeKey = "0123456789abcdef",
                    Server = new PinnedServerEndpoint
                    {
                        HostKey = "chat.example.test:443",
                        WebSocketUrl = "wss://chat.example.test/ws/",
                        ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                    },
                    OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
                    OrganizationName = "Organization",
                    OrganizationSlug = "organization",
                    MemberId = ChannelSessionFixture.Me,
                    DisplayName = "Tôi",
                    EffectivePermissions = new HashSet<string> { OmnichannelPermissions.Read, OmnichannelPermissions.Handle },
                },
                socket,
                localStore: store);

            // The workspace owns the session and disposes it.
            h.Vm = new WorkspaceViewModel(
                h.Session,
                new SynchronousUIDispatcher(),
                new LocalizationService(),
                new InMemoryFilePickerService(),
                clipboardTextWriter: static _ => Task.CompletedTask);
            return h;
        }

        public QuickLabelAssignmentItemViewModel Toggle(Guid tagId)
            => this.Vm.Room.QuickLabels.Items.Single(i => i.LabelId == tagId);

        public void PushConversation(Guid contactId, params Guid[] tags) => _conversation!(Snapshot(s_room, contactId, tags));

        public void PushConversation(Guid contactId, string name)
            => _conversation!(Snapshot(s_room, contactId, []) with { ContactDisplayName = name });

        public void PushContact(Guid contactId, string phone)
            => _contact!(new ChannelContactSnapshot(contactId, this.Names.GetValueOrDefault(contactId, "Khách"), phone, Guid.Empty, [], 0));

        public void PushContactsChanged() => _contacts!(new ContactsChangedPush(ContactsChangeKind.SnapshotChanged, Guid.Empty));

        public async Task<ConversationRoomItem> StoredAsync()
            => (await this.Session.LoadCachedRoomsAsync().ConfigureAwait(true)).Single(r => r.RoomId == s_room);

        public bool Asked(Guid contactId) => _held.ContainsKey(contactId);

        public void Answer(Guid contactId, string phone)
        {
            foreach (TaskCompletionSource<GetChannelContactOutcome> held in _held[contactId])
            {
                _ = held.TrySetResult(Found(contactId, phone));
            }
        }

        public void Fail(Guid contactId)
        {
            foreach (TaskCompletionSource<GetChannelContactOutcome> held in _held[contactId])
            {
                _ = held.TrySetResult(new GetChannelContactOutcome(OpStatus.Fault, null));
            }
        }

        private static GetChannelContactOutcome Found(Guid contactId, string phone)
            => new(OpStatus.Ok, new ChannelContactSnapshot(contactId, "Khách", phone, Guid.Empty, [], 0));

        private static ConversationSnapshot Snapshot(Guid roomId, Guid contactId, Guid[] tags)
            => ChannelSessionFixture.Conv(roomId, contactId, tags) with { ChannelAccountId = s_account };

        private Task<GetChannelContactOutcome> ReadAsync(Guid contactId)
        {
            this.Reads++;
            if (this.ReadsFail)
            {
                return Task.FromResult(new GetChannelContactOutcome(OpStatus.Fault, null));
            }

            if (!this.Hold)
            {
                Guid stays = this.MergedInto.GetValueOrDefault(contactId, contactId);
                GetChannelContactOutcome found = Found(stays, this.Phones.GetValueOrDefault(stays, string.Empty));
                return Task.FromResult(found with { Contact = found.Contact! with { DisplayName = this.Names.GetValueOrDefault(stays, "Khách") } });
            }

            TaskCompletionSource<GetChannelContactOutcome> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!_held.TryGetValue(contactId, out List<TaskCompletionSource<GetChannelContactOutcome>>? list))
            {
                _held[contactId] = list = [];
            }

            list.Add(held);
            return held.Task;
        }
    }
}
