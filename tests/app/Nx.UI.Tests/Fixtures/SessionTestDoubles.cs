// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.Core;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Session;
using Nx.Shell.Services.Storage;
using Nx.Socket.Chat.Labels;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures.Fakes;
using Xunit;

namespace Nx.UI.Tests.Fixtures;

/// <summary>Reads or clears the calls made on every feature client of a substituted session.</summary>
internal static class SocketSubstituteCalls
{
    public static IEnumerable<ICall> FeatureCalls(this ISocketSession socket)
        => Clients(socket).SelectMany(static c => c.ReceivedCalls());

    public static void ClearFeatureCalls(this ISocketSession socket)
    {
        foreach (object client in Clients(socket))
        {
            client.ClearReceivedCalls();
        }
    }

    private static IEnumerable<object> Clients(ISocketSession socket)
        => [.. typeof(ISocketSession).GetProperties()
            .Where(static p => p.PropertyType.IsInterface)
            .Select(p => p.GetValue(socket)!)];
}

/// <summary>Counts <see cref="Post"/> calls so tests can prove no code captured a synchronization context.</summary>
internal sealed class CountingSynchronizationContext : SynchronizationContext
{
    private int _posts;

    public int PostCount => Volatile.Read(ref _posts);

    public override void Post(SendOrPostCallback d, object? state)
    {
        _ = Interlocked.Increment(ref _posts);
        base.Post(d, state);
    }

    public override void Send(SendOrPostCallback d, object? state)
    {
        _ = Interlocked.Increment(ref _posts);
        base.Send(d, state);
    }
}

/// <summary>Mutable stand-in for the session state the collaborators read live.</summary>
internal sealed class FakeWorkspaceSessionState : IWorkspaceSessionState
{
    public string QuoteAuthorFallback => "quoted";

    public ServerAccountDescriptor Account { get; set; } = SessionHarness.NewAccount();

    public OmnichannelPermissionSet OmnichannelPermissions { get; set; } = OmnichannelPermissionSet.Empty;

    public bool IsDisposed { get; set; }
}

/// <summary>Answers the sidecar presign and PUT calls so attachment uploads succeed without a network.</summary>
internal sealed class FakeSidecarHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response = request.Method == HttpMethod.Post
            ? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\"url\":\"https://s3.example.test/object\",\"method\":\"PUT\",\"expiresAtUnixMs\":1}",
                    Encoding.UTF8,
                    "application/json"),
            }
            : new HttpResponseMessage(HttpStatusCode.OK);
        return Task.FromResult(response);
    }
}

/// <summary>
/// Builds a <see cref="SocketWorkspaceSession"/> over a substituted <see cref="ISocketSession"/> and records the
/// order of every subscribe, subscription dispose and socket dispose in <see cref="Log"/>.
/// </summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
internal sealed class SessionHarness : IAsyncDisposable
{
    public static readonly Guid Me = Guid.Parse("01930000-0000-7000-8000-00000000f100");
    public static readonly Guid Room = Guid.Parse("01930000-0000-7000-8000-00000000f201");
    public static readonly Guid Other = Guid.Parse("01930000-0000-7000-8000-00000000f301");

    public static readonly string[] SubscribeOrder =
    [
        "SubscribeRoomTimeline",
        "SubscribeRoomListChanged",
        "SubscribeRoomMembersChanged",
        "SubscribeConversationLabelsChanged",
        "SubscribeContactsChanged",
        "SubscribeChannelMessages",
        "SubscribeConversationChanged",
        "SubscribeConversationRemoved",
        "SubscribeChannelAccountStatusChanged",
        "SubscribeTagsChanged",
        "SubscribeQuickRepliesChanged",
        "SubscribeChannelContactChanged",
        "SubscribeMemberPermissionsChanged",
        "SubscribeOrganizationAdminChanged",
    ];

    private readonly Lock _logLock = new();
    private readonly List<string> _log = [];
    private Action? _contacts;
    private Action<QuickReplyScope>? _quickReplies;
    private Action<ChannelMessageSnapshot>? _channelMessage;
    private Action<ConversationSnapshot>? _conversation;
    private Action<ChannelAccountSnapshot>? _channelAccount;
    private Action<Guid>? _conversationRemoved;
    private Action<ConversationMarkerSnapshot>? _conversationMarker;
    private Action<IReadOnlyList<TagSnapshot>>? _tags;
    private Action<ChannelContactSnapshot>? _channelContact;
    private Action<string[]>? _memberPermissions;
    private Action<bool>? _organizationAdmin;
    private Action<ChatTimelinePush>? _timeline;
    private Action<ChatRoomListPush>? _roomList;
    private Action<Guid>? _roomMembers;

    public SessionHarness(string[] permissions, HttpClient? http = null, ILocalWorkspaceStore? store = null, bool mustChangePassword = false, TimeProvider? time = null)
    {
        this.Socket = Substitute.For<ISocketSession>();
        _ = this.Socket.Messages.SubscribeRoomTimeline(Arg.Any<Action<ChatTimelinePush>>())
            .Returns(ci =>
            {
                _timeline = ci.Arg<Action<ChatTimelinePush>>();
                return this.Subscribed("SubscribeRoomTimeline");
            });
        _ = this.Socket.Rooms.SubscribeRoomListChanged(Arg.Any<Action<ChatRoomListPush>>())
            .Returns(ci =>
            {
                _roomList = ci.Arg<Action<ChatRoomListPush>>();
                return this.Subscribed("SubscribeRoomListChanged");
            });
        _ = this.Socket.Rooms.SubscribeRoomMembersChanged(Arg.Any<Action<Guid>>())
            .Returns(ci =>
            {
                _roomMembers = ci.Arg<Action<Guid>>();
                return this.Subscribed("SubscribeRoomMembersChanged");
            });
        _ = this.Socket.Labels.SubscribeConversationLabelsChanged(Arg.Any<Action<IReadOnlyList<ConversationLabelSnapshot>>>())
            .Returns(_ => this.Subscribed("SubscribeConversationLabelsChanged"));
        _ = this.Socket.Contacts.SubscribeContactsChanged(Arg.Any<Action>())
            .Returns(ci =>
            {
                _contacts = ci.Arg<Action>();
                return this.Subscribed("SubscribeContactsChanged");
            });
        _ = this.Socket.ChannelMessages.SubscribeChannelMessages(Arg.Any<Action<ChannelMessageSnapshot>>())
            .Returns(ci =>
            {
                _channelMessage = ci.Arg<Action<ChannelMessageSnapshot>>();
                return this.Subscribed("SubscribeChannelMessages");
            });
        _ = this.Socket.Conversations.SubscribeConversationChanged(Arg.Any<Action<ConversationSnapshot>>())
            .Returns(ci =>
            {
                _conversation = ci.Arg<Action<ConversationSnapshot>>();
                return this.Subscribed("SubscribeConversationChanged");
            });
        _ = this.Socket.Conversations.SubscribeConversationRemoved(Arg.Any<Action<Guid>>())
            .Returns(ci =>
            {
                _conversationRemoved = ci.Arg<Action<Guid>>();
                return this.Subscribed("SubscribeConversationRemoved");
            });
        _ = this.Socket.Conversations.SubscribeConversationMarkerChanged(Arg.Any<Action<ConversationMarkerSnapshot>>())
            .Returns(ci =>
            {
                _conversationMarker = ci.Arg<Action<ConversationMarkerSnapshot>>();
                return Substitute.For<IDisposable>();
            });
        _ = this.Socket.ChannelAccounts.SubscribeChannelAccountStatusChanged(Arg.Any<Action<ChannelAccountSnapshot>>())
            .Returns(ci =>
            {
                _channelAccount = ci.Arg<Action<ChannelAccountSnapshot>>();
                return this.Subscribed("SubscribeChannelAccountStatusChanged");
            });
        _ = this.Socket.Tags.SubscribeTagsChanged(Arg.Any<Action<IReadOnlyList<TagSnapshot>>>())
            .Returns(ci =>
            {
                _tags = ci.Arg<Action<IReadOnlyList<TagSnapshot>>>();
                return this.Subscribed("SubscribeTagsChanged");
            });
        _ = this.Socket.QuickReplies.SubscribeQuickRepliesChanged(Arg.Any<Action<QuickReplyScope>>())
            .Returns(ci =>
            {
                _quickReplies = ci.Arg<Action<QuickReplyScope>>();
                return this.Subscribed("SubscribeQuickRepliesChanged");
            });
        _ = this.Socket.ChannelContacts.SubscribeChannelContactChanged(Arg.Any<Action<ChannelContactSnapshot>>())
            .Returns(ci =>
            {
                _channelContact = ci.Arg<Action<ChannelContactSnapshot>>();
                return this.Subscribed("SubscribeChannelContactChanged");
            });
        _ = this.Socket.Roles.SubscribeMemberPermissionsChanged(Arg.Any<Action<string[]>>())
            .Returns(ci =>
            {
                _memberPermissions = ci.Arg<Action<string[]>>();
                return this.Subscribed("SubscribeMemberPermissionsChanged");
            });
        _ = this.Socket.Roles.SubscribeOrganizationAdminChanged(Arg.Any<Action<bool>>())
            .Returns(ci =>
            {
                _organizationAdmin = ci.Arg<Action<bool>>();
                return this.Subscribed("SubscribeOrganizationAdminChanged");
            });
#pragma warning disable CA2012 // NSubstitute configuration call, the ValueTask is never consumed.
        _ = this.Socket.DisposeAsync().Returns(_ =>
        {
            this.Append("SocketDispose");
            return ValueTask.CompletedTask;
        });
#pragma warning restore CA2012

        ILocalWorkspaceStore workspaceStore = store ?? MemoryStore.Open("0123456789abcdef");
        if (workspaceStore is LoggedWorkspaceStore logged)
        {
            logged.Sink = this.Append;
        }

        this.Session = new SocketWorkspaceSession(
            NewAccount(permissions),
            this.Socket,
            localStore: workspaceStore,
            time: time,
            storageClient: http is null ? null : new SidecarStorageHttpClient(RandomScope(), http),
            mustChangePassword: mustChangePassword);
    }

    public ISocketSession Socket { get; }

    /// <summary>Gets or sets the organization directory <see cref="SeedChannelRoomsAsync"/> arranges.</summary>
    public OrganizationMemberSnapshot[] Directory { get; set; } = [];

    public SocketWorkspaceSession Session { get; }

    public IReadOnlyList<string> Log
    {
        get
        {
            lock (_logLock)
            {
                return [.. _log];
            }
        }
    }

    public static ServerAccountDescriptor NewAccount(params string[] permissions)
        => TestAccounts.Descriptor(Me, permissions: new HashSet<string>(permissions));

    public static string RandomScope() => Guid.NewGuid().ToString("N")[..16];

    public void PushContacts() => _contacts!();

    public void PushQuickReplies(QuickReplyScope scope) => _quickReplies!(scope);

    public void PushChannelMessage(ChannelMessageSnapshot push) => _channelMessage!(push);

    public void PushConversation(ConversationSnapshot push) => _conversation!(push);

    public void PushConversationRemoved(Guid conversationId) => _conversationRemoved!(conversationId);

    public void PushConversationMarker(ConversationMarkerSnapshot push) => _conversationMarker!(push);

    public void PushChannelAccount(ChannelAccountSnapshot push) => _channelAccount!(push);

    public void PushTags(params TagSnapshot[] tags) => _tags!(tags);

    public void PushChannelContact(ChannelContactSnapshot push) => _channelContact!(push);

    public void PushMemberPermissions(params string[] nodes) => _memberPermissions!(nodes);

    public void PushOrganizationAdmin(bool isOrganizationAdmin) => _organizationAdmin!(isOrganizationAdmin);

    public void PushTimeline(ChatTimelinePush push) => _timeline!(push);

    public void PushRoomList(ChatRoomListPush push) => _roomList!(push);

    public void PushRoomMembersChanged(Guid roomId) => _roomMembers!(roomId);

    /// <summary>Appends a free-form entry to <see cref="Log"/> so a test can interleave its own markers.</summary>
    public void Mark(string entry) => this.Append(entry);

    /// <summary>Loads the given conversations as omnichannel rooms (chat sync ok and empty, conversation sync ok).</summary>
    public async Task SeedChannelRoomsAsync(params ConversationSnapshot[] conversations)
    {
        _ = this.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(OpStatus.Ok, []));
        _ = this.Socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationsOutcome(OpStatus.Ok, conversations));
        _ = this.Socket.Members.DirectoryPageAsync()
            .Returns(NameDirectory.Page((OpStatus.Ok, this.Directory)));
        _ = await this.Session.LoadRoomsAsync().ConfigureAwait(false);
    }

    public ValueTask DisposeAsync() => this.Session.DisposeAsync();

    private IDisposable Subscribed(string name)
    {
        this.Append(name);
        IDisposable subscription = Substitute.For<IDisposable>();
        subscription.When(s => s.Dispose()).Do(_ => this.Append("Dispose:" + name));
        return subscription;
    }

    private void Append(string entry)
    {
        lock (_logLock)
        {
            _log.Add(entry);
        }
    }
}

/// <summary>The account a test signs a session in with.</summary>
internal static class TestAccounts
{
    public static ServerAccountDescriptor Descriptor(
        Guid memberId,
        string displayName = "Tôi",
        IReadOnlySet<string>? permissions = null,
        string scopeKey = "0123456789abcdef")
        => new()
        {
            ScopeKey = scopeKey,
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "Organization",
            OrganizationSlug = "organization",
            MemberId = memberId,
            DisplayName = displayName,
            EffectivePermissions = permissions ?? new HashSet<string>(),
        };
}

/// <summary>In-memory store that logs every room write into the harness log and can be told to fail it.</summary>
internal sealed class LoggedWorkspaceStore : ILocalWorkspaceStore
{
    private readonly LocalWorkspaceStore _inner = MemoryStore.Open("0123456789abcdef");

    public Action<string>? Sink { get; set; }

    /// <summary>For a test of a second run: the store in memory stays open when a session closes it, as the store on disk keeps its rows.</summary>
    public bool OutlivesSessions { get; init; }

    public event Action<ReleasedFiles>? FilesReleased
    {
        add => _inner.FilesReleased += value;
        remove => _inner.FilesReleased -= value;
    }

    public bool ThrowOnUpsertRoom { get; set; }

    /// <summary>A write that removes messages fails, as on a full disk.</summary>
    public bool ThrowOnRemovals { get; set; }

    public bool CancelOnUpsertRoom { get; set; }

    public bool ThrowOnRemoveRoom { get; set; }

    public bool ThrowOnLoadRooms { get; set; }

    /// <summary>A room write waits for this before it reaches the store.</summary>
    public Task HoldRoomWrite { get; set; } = Task.CompletedTask;

    /// <summary>A push write waits for this before it reaches the store.</summary>
    public Task HoldPushWrite { get; set; } = Task.CompletedTask;

    /// <summary>A room list replacement waits for this before it reaches the store.</summary>
    public Task HoldReplacement { get; set; } = Task.CompletedTask;

    /// <summary>Completes once a room list replacement is waiting to reach the store.</summary>
    public TaskCompletionSource ReplacementReached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string ScopeKey => _inner.ScopeKey;

    public Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default)
        => this.ThrowOnLoadRooms ? throw new InvalidOperationException("store failed") : _inner.LoadRoomsAsync(ct);

    public IRoomListReplacement BeginRoomListReplacement() => new HeldReplacement(_inner.BeginRoomListReplacement(), this);

    public Task SetStrangerFlagsAsync(IReadOnlySet<Guid> friendMemberIds, CancellationToken ct = default)
        => _inner.SetStrangerFlagsAsync(friendMemberIds, ct);

    public Task UpsertRoomAsync(ConversationRoomItem room, CancellationToken ct = default)
    {
        this.Sink?.Invoke("UpsertRoom");
        if (this.CancelOnUpsertRoom)
        {
            throw new OperationCanceledException();
        }

        if (this.ThrowOnUpsertRoom)
        {
            throw new InvalidOperationException("store failed");
        }

        return this.HoldRoomWrite.IsCompleted ? _inner.UpsertRoomAsync(room, ct) : this.UpsertHeldAsync(room, ct);
    }

    private async Task UpsertHeldAsync(ConversationRoomItem room, CancellationToken ct)
    {
        await this.HoldRoomWrite.ConfigureAwait(false);
        await _inner.UpsertRoomAsync(room, ct).ConfigureAwait(false);
    }

    public int RemoveRoomCalls { get; private set; }

    public Task RemoveRoomAsync(Guid roomId, CancellationToken ct = default)
        => ++this.RemoveRoomCalls > 0 && this.ThrowOnRemoveRoom ? throw new InvalidOperationException("store failed") : _inner.RemoveRoomAsync(roomId, ct);

    public Task DeleteMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default) => _inner.DeleteMessageAsync(roomId, messageId, ct);

    public Task ClearRoomMessagesAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
        => this.ThrowOnRemovals ? throw new InvalidOperationException("store failed") : _inner.ClearRoomMessagesAsync(roomId, upToRoomSeq, ct);

    public int LoadMessagesCalls { get; private set; }

    public int HighestRoomSeqCalls { get; private set; }

    public Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, int limit, CancellationToken ct = default)
    {
        this.LoadMessagesCalls++;
        return _inner.LoadMessagesAsync(roomId, limit, ct);
    }

    public Task<long?> GetHighestRoomSeqAsync(Guid roomId, CancellationToken ct = default)
    {
        this.HighestRoomSeqCalls++;
        return _inner.GetHighestRoomSeqAsync(roomId, ct);
    }

    public Task UpsertMessagesAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, CancellationToken ct = default) => _inner.UpsertMessagesAsync(roomId, messages, ct);

    public Task ApplyRoomSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, bool replaceRoomMessages, RoomRemovals removals, CancellationToken ct = default)
        => this.ThrowOnRemovals ? throw new InvalidOperationException("store failed") : _inner.ApplyRoomSyncAsync(roomId, messages, replaceRoomMessages, removals, ct);

    public Task<IReadOnlyDictionary<Guid, long>> GetRoomSeqsAsync(Guid roomId, CancellationToken ct = default) => _inner.GetRoomSeqsAsync(roomId, ct);

    public Task ApplyConversationSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, long cursor, bool replaceRoomMessages, CancellationToken ct = default) => _inner.ApplyConversationSyncAsync(roomId, messages, cursor, replaceRoomMessages, ct);

    public async Task<bool> UpsertPushedMessageAsync(Guid roomId, StoredMessage message, CancellationToken ct = default)
    {
        await this.HoldPushWrite.ConfigureAwait(false);
        return await _inner.UpsertPushedMessageAsync(roomId, message, ct).ConfigureAwait(false);
    }

    public Task UpdatePollAsync(Guid roomId, Guid messageId, PollItem poll, CancellationToken ct = default) => _inner.UpdatePollAsync(roomId, messageId, poll, ct);

    public Task UpdateChannelPollAsync(Guid roomId, Guid messageId, ChannelPollItem poll, CancellationToken ct = default) => _inner.UpdateChannelPollAsync(roomId, messageId, poll, ct);

    public Task UpdateFriendInviteAsync(Guid roomId, Guid messageId, ChannelFriendInviteItem invite, CancellationToken ct = default) => _inner.UpdateFriendInviteAsync(roomId, messageId, invite, ct);

    public Task<long> GetHighestModSeqAsync(Guid roomId, CancellationToken ct = default) => _inner.GetHighestModSeqAsync(roomId, ct);

    public Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default) => _inner.LoadMembersAsync(roomId, ct);

    public Task ReplaceMembersAsync(Guid roomId, IReadOnlyList<ConversationMemberItem> members, CancellationToken ct = default) => _inner.ReplaceMembersAsync(roomId, members, ct);

    public Task<IReadOnlyList<MemberNameEntry>> LoadMemberNamesAsync(CancellationToken ct = default) => _inner.LoadMemberNamesAsync(ct);

    public Task SaveMemberNamesAsync(IReadOnlyList<MemberNameEntry> names, CancellationToken ct = default) => _inner.SaveMemberNamesAsync(names, ct);

    public Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default) => _inner.LoadLabelsAsync(ct);

    public Task ReplaceLabelsAsync(IReadOnlyList<ConversationLabelItem> labels, CancellationToken ct = default) => _inner.ReplaceLabelsAsync(labels, ct);

    public Task<IReadOnlyDictionary<Guid, RoomDraftState>> LoadDraftsAsync(CancellationToken ct = default) => _inner.LoadDraftsAsync(ct);

    public Task SaveDraftAsync(Guid roomId, RoomDraftState? draft, CancellationToken ct = default) => _inner.SaveDraftAsync(roomId, draft, ct);

    public Task<IReadOnlyList<KeptMessage>> LoadKeptMessagesAsync(CancellationToken ct = default) => _inner.LoadKeptMessagesAsync(ct);

    public Task SaveKeptMessageAsync(KeptMessage kept, CancellationToken ct = default) => _inner.SaveKeptMessageAsync(kept, ct);

    public Task RemoveKeptMessageAsync(Guid roomId, Guid clientMessageId, CancellationToken ct = default) => _inner.RemoveKeptMessageAsync(roomId, clientMessageId, ct);

    public Task<IReadOnlyDictionary<Guid, string>> LoadSavedAttachmentPathsAsync(CancellationToken ct = default) => _inner.LoadSavedAttachmentPathsAsync(ct);

    public Task SetSavedAttachmentPathAsync(Guid messageId, string localPath, CancellationToken ct = default) => _inner.SetSavedAttachmentPathAsync(messageId, localPath, ct);

    public ValueTask DisposeAsync() => this.OutlivesSessions ? ValueTask.CompletedTask : _inner.DisposeAsync();

    private sealed class HeldReplacement(IRoomListReplacement replacement, LoggedWorkspaceStore store) : IRoomListReplacement
    {
        public async Task ReplaceAsync(IReadOnlyList<ConversationRoomItem> rooms, CancellationToken ct = default)
        {
            _ = store.ReplacementReached.TrySetResult();
            await store.HoldReplacement.ConfigureAwait(false);
            await replacement.ReplaceAsync(rooms, ct).ConfigureAwait(false);
        }

        public void Dispose() => replacement.Dispose();
    }
}

/// <summary>Builders for the omnichannel wire snapshots the behaviour tests push.</summary>
internal static class ChannelSnapshots
{
    public static readonly Guid Contact = Guid.Parse("01930000-0000-7000-8000-00000000f401");
    public static readonly Guid Account = Guid.Parse("01930000-0000-7000-8000-00000000f501");

    public static ConversationSnapshot Conv(
        Guid id,
        Guid? contact = null,
        Guid? account = null,
        long lastSeq = 3,
        long lastRead = 0,
        Guid[]? tags = null,
        Guid[]? assignees = null)
        => new(
            id,
            account ?? Account,
            ChannelKind.ZaloPersonal,
            contact ?? Contact,
            "Khách",
            Guid.Empty,
            lastSeq,
            lastRead,
            0,
            1_700_000_000_000,
            "preview",
            assignees ?? [],
            tags ?? []);

    public static ChannelMessageSnapshot Msg(Guid conversation, long seq, Guid sender = default, MessageDirection direction = MessageDirection.Inbound)
        => new(
            Guid.NewGuid(),
            conversation,
            seq,
            direction,
            sender,
            Guid.Empty,
            $"m{seq}",
            Guid.Empty,
            string.Empty,
            string.Empty,
            0,
            DeliveryState.Sent,
            1_700_000_000_000 + seq,
            Guid.Empty,
            false,
            Reaction.None,
            Reaction.None);

    /// <summary>The message as the mapper shows it in a customer room.</summary>
    public static ChatMessageItem Map(ChannelMessageSnapshot snapshot)
        => OmnichannelModelMapper.MapMessage(
            snapshot,
            new ConversationRoomItem
            {
                RoomId = snapshot.ConversationId,
                Section = WorkspaceSection.Omnichannel,
                Kind = ConversationKind.ExternalCustomer,
                ExternalChannel = ChannelKind.ZaloPersonal,
                Title = "Khách",
            },
            Guid.NewGuid(),
            "Tôi",
            new Dictionary<Guid, string>());

    public static ChannelAccountSnapshot AccountSnap(ChannelAccountState state, Guid? id = null, Guid manager = default, string name = "Zalo A")
        => new(id ?? Account, ChannelKind.ZaloPersonal, name, state, string.Empty, 0, manager);
}

/// <summary>One shared body for the ten room-management pass-through methods (facade and collaborator tests).</summary>
internal static class RoomManagementPassThroughCases
{
    public static readonly string[] Names =
    [
        "AddRoomMembersAsync",
        "RemoveRoomMemberAsync",
        "SetRoomMemberRoleAsync",
        "UpdateRoomProfileAsync",
        "UpdateRoomManagementAsync",
        "LeaveRoomAsync",
        "DeleteRoomAsync",
        "SetRoomPreferenceAsync",
        "SetRoomNotifyLevelAsync",
        "SetRoomSharingBlockedAsync",
        "ClearRoomHistoryAsync",
        "ClearRoomHistoryForEveryoneAsync",
        "SetMessagePinnedAsync",
        "DeleteRoomBoardItemAsync",
    ];

    public static TheoryData<string> All() => [.. Names];

    /// <summary>Arranges the matching socket call to return <paramref name="expected"/>, invokes the target, verifies one call with the same arguments.</summary>
    public static Task<OpStatus> InvokeAndVerify(
        string name,
        IWorkspaceSession target,
        ISocketSession socket,
        Task<OpStatus> expected)
    {
        Guid room = SessionHarness.Room;
        Guid other = SessionHarness.Other;
        using CancellationTokenSource cts = new();
        CancellationToken ct = cts.Token;
        Task<OpStatus> actual;
        switch (name)
        {
            case "AddRoomMembersAsync":
                _ = socket.Rooms.AddRoomMembersAsync(room, Arg.Is<Guid[]>(a => a.SequenceEqual(new[] { other })), ct).Returns(expected);
                actual = target.RoomManagement.AddRoomMembersAsync(room, [other], ct);
                _ = socket.Rooms.Received(1).AddRoomMembersAsync(room, Arg.Is<Guid[]>(a => a.SequenceEqual(new[] { other })), ct);
                break;
            case "RemoveRoomMemberAsync":
                _ = socket.Rooms.RemoveRoomMemberAsync(room, other, ct).Returns(expected);
                actual = target.RoomManagement.RemoveRoomMemberAsync(room, other, ct);
                _ = socket.Rooms.Received(1).RemoveRoomMemberAsync(room, other, ct);
                break;
            case "SetRoomMemberRoleAsync":
                _ = socket.Rooms.SetRoomMemberRoleAsync(room, other, RoomMemberRole.Moderator, ct).Returns(expected);
                actual = target.RoomManagement.SetRoomMemberRoleAsync(room, other, RoomMemberRole.Moderator, ct);
                _ = socket.Rooms.Received(1).SetRoomMemberRoleAsync(room, other, RoomMemberRole.Moderator, ct);
                break;
            case "UpdateRoomProfileAsync":
                _ = socket.Rooms.UpdateRoomProfileAsync(room, "Tên", "Chủ đề", other, ct).Returns(expected);
                actual = target.RoomManagement.UpdateRoomProfileAsync(room, "Tên", "Chủ đề", other, ct);
                _ = socket.Rooms.Received(1).UpdateRoomProfileAsync(room, "Tên", "Chủ đề", other, ct);
                break;
            case "UpdateRoomManagementAsync":
                _ = socket.Rooms.UpdateRoomManagementAsync(room, RoomMemberPermissions.SendMessages, true, false, 3600, ct).Returns(expected);
                actual = target.RoomManagement.UpdateRoomManagementAsync(room, RoomMemberPermissions.SendMessages, true, false, 3600, ct);
                _ = socket.Rooms.Received(1).UpdateRoomManagementAsync(room, RoomMemberPermissions.SendMessages, true, false, 3600, ct);
                break;
            case "LeaveRoomAsync":
                _ = socket.Rooms.LeaveRoomAsync(room, ct).Returns(expected);
                actual = target.RoomPreferences.LeaveRoomAsync(room, ct);
                _ = socket.Rooms.Received(1).LeaveRoomAsync(room, ct);
                break;
            case "DeleteRoomAsync":
                _ = socket.Rooms.DeleteRoomAsync(room, ct).Returns(expected);
                actual = target.RoomManagement.DeleteRoomAsync(room, ct);
                _ = socket.Rooms.Received(1).DeleteRoomAsync(room, ct);
                break;
            case "SetRoomPreferenceAsync":
                _ = socket.Rooms.SetRoomPreferenceAsync(room, true, 99L, true, ct).Returns(expected);
                actual = target.SetRoomPreferenceAsync(room, true, 99L, true, ct);
                _ = socket.Rooms.Received(1).SetRoomPreferenceAsync(room, true, 99L, true, ct);
                break;
            case "SetRoomNotifyLevelAsync":
                _ = socket.Rooms.SetRoomNotifyLevelAsync(room, NotifyLevel.Mentions, ct).Returns(expected);
                actual = target.RoomPreferences.SetRoomNotifyLevelAsync(room, NotifyLevel.Mentions, ct);
                _ = socket.Rooms.Received(1).SetRoomNotifyLevelAsync(room, NotifyLevel.Mentions, ct);
                break;
            case "SetRoomSharingBlockedAsync":
                _ = socket.Rooms.SetRoomSharingBlockedAsync(room, true, ct).Returns(expected);
                actual = target.RoomManagement.SetRoomSharingBlockedAsync(room, true, ct);
                _ = socket.Rooms.Received(1).SetRoomSharingBlockedAsync(room, true, ct);
                break;
            case "ClearRoomHistoryAsync":
                _ = socket.Rooms.ClearRoomHistoryAsync(room, 42L, ct).Returns(expected);
                actual = target.RoomPreferences.ClearRoomHistoryAsync(room, 42L, ct);
                _ = socket.Rooms.Received(1).ClearRoomHistoryAsync(room, 42L, ct);
                break;
            case "ClearRoomHistoryForEveryoneAsync":
                _ = socket.Rooms.ClearRoomHistoryForEveryoneAsync(room, 42L, ct).Returns(expected);
                actual = target.RoomPreferences.ClearRoomHistoryForEveryoneAsync(room, 42L, ct);
                _ = socket.Rooms.Received(1).ClearRoomHistoryForEveryoneAsync(room, 42L, ct);
                break;
            case "SetMessagePinnedAsync":
                _ = socket.Messages.SetMessagePinnedAsync(room, other, true, ct).Returns(expected);
                actual = target.MessageActions.SetMessagePinnedAsync(room, other, true, ct);
                _ = socket.Messages.Received(1).SetMessagePinnedAsync(room, other, true, ct);
                break;
            case "DeleteRoomBoardItemAsync":
                _ = socket.Rooms.DeleteRoomBoardItemAsync(room, other, ct).Returns(expected);
                actual = target.RoomBoard.DeleteRoomBoardItemAsync(room, other, ct);
                _ = socket.Rooms.Received(1).DeleteRoomBoardItemAsync(room, other, ct);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown pass-through case.");
        }

        return actual;
    }
}
