// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Composer;
using Nx.Shell.Services.Contacts;
using Nx.Shell.Services.Conversations;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Rooms;
using Nx.Shell.Services.Storage;
using Nx.Shell.Services.Timeline;
using Nx.Socket.Chat.Labels;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Sessions;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.Shell.Services.Session;

/// <summary>
/// Live <see cref="IWorkspaceSession"/> wrapping a key-pinned <see cref="ISocketSession"/> over Nalix WebSocket.
/// </summary>
public sealed partial class SocketWorkspaceSession : IWorkspaceSession, IWorkspaceSessionState
{
    private readonly ISocketSession _socket;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly WorkspaceObjectTransferService _objectTransfer;
    private readonly QuickReplySessionService _quickReplies;
    private readonly ContactSessionService _contacts;
    private readonly ProfileSessionService _profile;
    private readonly RoomManagementSessionService _roomManagement;
    private readonly AttachmentSessionService _attachments;
    private readonly MessageSearchSessionService _search;
    private readonly CustomerStoreGate _store;
    private readonly List<IDisposable> _subscriptions = [];
    private readonly RoomListPushService _roomList;
    private readonly RoomSyncSessionService _roomSync;
    private readonly HiddenHistoryPushService _hiddenHistory;
    private readonly ChatMessageSendService _messageSend;
    private readonly ConversationLabelSessionService _labels;
    private readonly OmnichannelRoomSessionService _omnichannelRooms;
    private readonly OmnichannelPushMapper _channelPush;
    private readonly ChannelRoomStore _channelRoomStore;
    private readonly TagSessionService _tags;
    private readonly ChannelContactSessionService _channelContacts;
    private readonly ReactionSessionService _reactions;
    private readonly PollSessionService _polls;
    private readonly ChannelRecallSessionService _channelRecall;
    private readonly ConversationMarkerSessionService _markers;
    private readonly InboxSessionService _inbox;
    private readonly ChannelAccountRegistry _channelAccounts;
    private readonly ChannelPollSessionService _channelPolls;
    private readonly ChannelFriendInviteSessionService _friendInvites;
    private readonly MemberDirectoryService _memberDirectory;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="SocketWorkspaceSession"/>.</summary>
    public SocketWorkspaceSession(
        ServerAccountDescriptor account,
        ISocketSession socket,
        LocalizationService? localization = null,
        TimeProvider? time = null,
        SidecarStorageHttpClient? storageClient = null,
        ILocalWorkspaceStore? localStore = null,
        SessionLifecycle? lifecycle = null,
        bool mustChangePassword = false,
        Func<byte[], CancellationToken, Task<OpenedLocalData>>? openLocalData = null)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(socket);

        this.Account = account;
        _socket = socket;
        _loc = localization ?? new LocalizationService();
        _time = time ?? TimeProvider.System;
        _openLocalData = openLocalData;
        _store = new CustomerStoreGate(localStore, account.ScopeKey, _time, openLocalData is not null);
        _objectTransfer = new WorkspaceObjectTransferService(socket.Storage, storageClient ?? new SidecarStorageHttpClient(account.ScopeKey, time: _time));
        _store.FilesReleased += _objectTransfer.Release;
        _quickReplies = new QuickReplySessionService(socket.QuickReplies, this);
        _contacts = new ContactSessionService(socket.Contacts, _store, this);
        _profile = new ProfileSessionService(socket.Members, _objectTransfer, this);
        _channelRoomStore = new ChannelRoomStore(_store, _time) { AfterRoomChanged = this.ReleaseWaiting };
        _store.IsTaken = _channelRoomStore.IsTaken;
        _roomManagement = new RoomManagementSessionService(socket.Rooms, socket.Messages, _objectTransfer, _loc, _time, _channelRoomStore, _store, (room, upTo) => _roomSync!.KeepCleared(room, upTo));
        _attachments = new AttachmentSessionService(socket.Messages, socket.ChannelMessages, _objectTransfer, _channelRoomStore, _store, this, _time);
        _search = new MessageSearchSessionService(socket.Messages, _loc, this);
        _tags = new TagSessionService(socket.Tags, this, _channelRoomStore);
        _channelContacts = new ChannelContactSessionService(socket.ChannelContacts, this, _channelRoomStore);
        _reactions = new ReactionSessionService(new ChannelReactionSessionService(socket.ChannelMessages, _channelRoomStore, _store, RoomSyncSessionService.CachedMessageLimit), new ChatReactionSessionService(socket.Messages, _store, RoomSyncSessionService.CachedMessageLimit), _channelRoomStore);
        _polls = new PollSessionService(
            socket.Polls,
            _store,
            _loc,
            this,
            message => this.MessageReceived?.Invoke(message),
            (roomId, messageId, poll) => this.PollChanged?.Invoke(roomId, messageId, poll));
        _channelRecall = new ChannelRecallSessionService(socket.ChannelMessages, _channelRoomStore, _time);
        _channelPolls = new ChannelPollSessionService(
            socket.ChannelMessages,
            _store,
            _time,
            (roomId, messageId, poll) => this.ChannelPollChanged?.Invoke(roomId, messageId, poll));
        _friendInvites = new ChannelFriendInviteSessionService(
            socket.ChannelFriends,
            _store,
            (roomId, messageId, invite) => this.ChannelFriendInviteChanged?.Invoke(roomId, messageId, invite));
        _channelAccounts = new ChannelAccountRegistry(socket.ChannelAccounts, this, _channelRoomStore);
        _memberDirectory = new MemberDirectoryService(socket.Members, this, _store);
        _memberDirectory.Changed += this.RaiseMemberNamesChanged;
        _messageActions = new MessageActionSessionService(socket.Messages);
        _inbox = new InboxSessionService(
            socket.Conversations, this, () => this.IsCustomerAccessWithheld,
            _memberDirectory.ResolveNamesAsync, _channelAccounts.IsSendUnavailable, _loc);
        this.InboxClient = _inbox;
        _markers = new ConversationMarkerSessionService(socket.Conversations, _channelRoomStore, _time, _inbox);
        _omnichannelRooms = new OmnichannelRoomSessionService(socket.Conversations, socket.ChannelMessages, _store, _channelRoomStore, _channelAccounts, _memberDirectory, _loc, this, _inbox);
        _channelPush = new OmnichannelPushMapper(_channelRoomStore, _channelAccounts, _memberDirectory, _loc, this);
        _roomSync = new RoomSyncSessionService(socket.Rooms, socket.Messages, _store, _loc, _time, this, _channelRoomStore, _omnichannelRooms.AppendRoomsAsync);
        _messageSend = new ChatMessageSendService(socket.Messages, socket.ChannelMessages, _store, _time, this, _channelRoomStore);
        _labels = new ConversationLabelSessionService(socket.Labels, _store);
        ConversationHistorySessionService history = new(socket.ChannelMessages, _channelRoomStore, _memberDirectory, _store, _loc, this, _time);

        _subscriptions.Add(_socket.Messages.SubscribeRoomTimeline(this.OnTimelinePush));
        _roomList = new RoomListPushService(socket.Rooms, _loc, _time, () => this.Account.MemberId, (id, seq, mentions) => this.RoomReadStateUpdated?.Invoke(id, seq, mentions));
        _store.RoomRowWritten = roomId => _roomSync.KeepRoomRow(roomId, null);
        _hiddenHistory = new HiddenHistoryPushService(socket.Rooms, _roomSync, _store, _loc, _time, () => this.Account.MemberId);
        _subscriptions.Add(_socket.Rooms.SubscribeRoomListChanged(new RoomCacheEviction(_store, push =>
        {
            _roomSync.OnRoomListPush(push);
            _hiddenHistory.OnPush(push);
            _roomList.OnPush(push);
        }).OnPush));
        _subscriptions.Add(_socket.Rooms.SubscribeRoomMembersChanged(roomId => this.RoomMembersChanged?.Invoke(roomId)));
        _subscriptions.Add(_socket.Labels.SubscribeConversationLabelsChanged(this.OnLabelsPush));
        _subscriptions.Add(_socket.Contacts.SubscribeContactsChanged(_contacts.OnContactsChanged));
        _subscriptions.Add(_socket.ChannelMessages.SubscribeChannelMessages(this.OnChannelMessagePush));
        _subscriptions.Add(_socket.Conversations.SubscribeConversationChanged(this.OnConversationPush));
        _subscriptions.Add(_socket.Conversations.SubscribeConversationRemoved(this.OnConversationRemovedPush));
        _subscriptions.Add(_socket.Conversations.SubscribeConversationMarkerChanged(_markers.OnPush));
        _subscriptions.Add(_socket.ChannelAccounts.SubscribeChannelAccountStatusChanged(_channelAccounts.OnPush));
        _subscriptions.Add(_socket.Tags.SubscribeTagsChanged(_tags.OnPush));
        _subscriptions.Add(_socket.QuickReplies.SubscribeQuickRepliesChanged(_quickReplies.OnChangedHint));
        CustomerBookSessionService book = new(socket.CustomerBook, socket.ChannelContacts, this, _channelAccounts);
        this.CustomerBook = book;
        _subscriptions.Add(_socket.ChannelContacts.SubscribeChannelContactChanged(contact =>
        {
            _channelContacts.OnPush(contact);
            book.OnContactPush(contact);
        }));
        _subscriptions.Add(_socket.Roles.SubscribeMemberPermissionsChanged(this.OnMemberPermissionsPush));
        _subscriptions.Add(_socket.Roles.SubscribeOrganizationAdminChanged(this.OnOrganizationAdminPush));
        _subscriptions.Add(_socket.Settings.SubscribeOrganizationProfileChanged(this.OnOrganizationProfilePush));
        _subscriptions.Add(_socket.Announcements.SubscribeAnnouncementsChanged(this.OnAnnouncementsPush));
        _canManageOrganizationProfile = GrantsOrganizationSettings(account.EffectivePermissions);
        _subscriptions.Add(_socket.ChannelMessages.SubscribeConversationHistoryFetchFinished(history.OnFinished));
        _subscriptions.Add(_socket.ChannelMessages.SubscribeChannelPollChanged(_channelPolls.OnChanged));
        _subscriptions.Add(_socket.ChannelMessages.SubscribeChannelPollReadFinished(_channelPolls.OnFinished));
        _subscriptions.Add(_socket.ChannelMessages.SubscribeChannelPollActionFinished(_channelPolls.OnActFinished));
        _subscriptions.Add(_socket.ChannelFriends.SubscribeChannelFriendInviteChanged(_friendInvites.OnChanged));
        this.Presence = new RoomPresenceBridge(socket.Messages, account.MemberId);
        this.AgentAvailabilityClient = new AgentAvailabilitySessionService(socket.Routing);
        this.FriendRequestClient = new ChannelFriendRequestSessionService(socket.ChannelFriends);
        this.GroupParticipantClient = new GroupParticipantSessionService(socket.GroupParticipants);
        this.ConversationHistoryClient = history;
        CustomerCareSessionService care = new(
            socket.Deals, socket.FollowUps, this, _channelRoomStore, socket.Customers, socket.ChannelContacts, _memberDirectory.ResolveNamesAsync);
        this.CustomerCareClient = care;
        _subscriptions.Add(_socket.Deals.SubscribeDealChanged(care.OnDealPush));
        _subscriptions.Add(_socket.FollowUps.SubscribeFollowUpChanged(care.OnTaskPush));
        _channelPermissions = OmnichannelPermissionSet.Create(account.EffectivePermissions);

        // A sign-in has its answer already; a restored session has none until it reaches the server.
        if (lifecycle?.Principal is { } signedIn)
        {
            this.ApplyCustomerAccess(OmnichannelPermissionSet.Create(signedIn.EffectivePermissions));
        }

        // With a temporary password nothing of the account is asked for until it is changed.
        _isPasswordChangeRequired = mustChangePassword;
        if (!mustChangePassword)
        {
            this.StartAccountServices();
        }

        this.AttachLifecycle(lifecycle);
    }

    /// <inheritdoc />
    public ServerAccountDescriptor Account { get; private set; }

    /// <inheritdoc />
    public IRoomPresenceSource Presence { get; }

    /// <inheritdoc />
    public IAgentAvailabilityClient AgentAvailabilityClient { get; }

    /// <inheritdoc />
    public IChannelFriendRequestClient FriendRequestClient { get; }

    /// <inheritdoc />
    public IGroupParticipantClient GroupParticipantClient { get; }

    /// <inheritdoc />
    public IConversationHistoryClient ConversationHistoryClient { get; }

    /// <inheritdoc />
    public ICustomerCareClient CustomerCareClient { get; }

    /// <inheritdoc />
    public ICustomerBook CustomerBook { get; }

    /// <inheritdoc />
    public IInboxClient InboxClient { get; }

    ServerAccountDescriptor IWorkspaceSessionState.Account
    {
        get => this.Account;
        set => this.Account = value;
    }

    OmnichannelPermissionSet IWorkspaceSessionState.OmnichannelPermissions => this.OmnichannelPermissions;

    bool IWorkspaceSessionState.IsDisposed => _disposed;

    /// <inheritdoc />
    public event Action<ChatMessageItem>? MessageReceived;

    /// <inheritdoc />
    public event Action<Guid, long, int>? RoomReadStateUpdated;

    /// <inheritdoc />
    public event Action<Guid>? RoomMembersChanged;

    /// <inheritdoc />
    public event Action<IReadOnlyList<ConversationLabelItem>>? LabelsChanged;

    /// <inheritdoc />
    public event Action<IReadOnlyList<ConversationRoomItem>>? RoomPreferencesChanged
    {
        add => _roomList.PreferencesChanged += value;
        remove => _roomList.PreferencesChanged -= value;
    }

    /// <inheritdoc />
    public event Action<RoomHistoryRemoval>? HistoryRemoved
    {
        add
        {
            _roomSync.HistoryRemoved += value;
            _hiddenHistory.RoomChanged += value;
        }

        remove
        {
            _roomSync.HistoryRemoved -= value;
            _hiddenHistory.RoomChanged -= value;
        }
    }

    /// <summary>The pushes of hidden history, for a test to wait on.</summary>
    internal HiddenHistoryPushService HiddenHistory => _hiddenHistory;

    /// <inheritdoc />
    public event Action<Guid, bool>? RoomRemoved
    {
        add => _roomList.RoomRemoved += value;
        remove => _roomList.RoomRemoved -= value;
    }

    /// <inheritdoc />
    public event Action? RateLimited
    {
        add => _socket.RateLimitRejected += value;
        remove => _socket.RateLimitRejected -= value;
    }

    /// <summary>The background catch-up the last room list sync started.</summary>
    internal Task ChannelCatchUp => _omnichannelRooms.CatchUp;

    /// <inheritdoc />
    public bool IsRoomKindKnown(Guid roomId)
        => _channelRoomStore.Contains(roomId) || _roomSync.IsInternalRoom(roomId);

    string IWorkspaceSessionState.QuoteAuthorFallback => this.QuoteAuthorFallback;

    private string QuoteAuthorFallback => _loc.Get("QuoteOriginalAuthorFallback");

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default)
    {
        // A list reload is also when a renamed member is picked up: nothing pushes a rename.
        _memberDirectory.Refresh();
        IReadOnlyList<ConversationRoomItem> rooms = await _roomSync.LoadRoomsAsync(ct).ConfigureAwait(false);

        // A list, also a cached one, makes conversations known without a push.
        foreach (Guid waiting in _channelRoomStore.WaitingRoomIds())
        {
            this.AnnounceWaiting(waiting);
        }

        return rooms;
    }

    /// <inheritdoc />
    public bool LastRoomListLoadFailed => _roomSync.LastRoomListFailed;

    // Without the room list the conversations were not asked for, whatever their own load said last.
    /// <inheritdoc />
    public bool LastConversationListLoadFailed => _roomSync.LastRoomListFailed || _omnichannelRooms.LastListFailed;

    /// <inheritdoc />
    public bool HasNoChannelAccount => _channelAccounts.HasNone;

    /// <inheritdoc />
    public async Task<(OpStatus Status, int MinPasswordLength)> ChangeOwnPasswordAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions = false,
        CancellationToken ct = default)
    {
        PasswordWriteSnapshot reply = await _socket.DeviceSessions
            .ChangeOwnPasswordAsync(currentPassword, newPassword, revokeOtherSessions, ct)
            .ConfigureAwait(false);
        if (reply.Status == OpStatus.Ok && _isPasswordChangeRequired)
        {
            // The server has changed it: no cancellation keeps the stored session asking for another change.
            await (_lifecycle?.PasswordChangedAsync(CancellationToken.None) ?? Task.CompletedTask).ConfigureAwait(false);
            this.EndPasswordChangeRequirement();
        }

        return (reply.Status, reply.MinPasswordLength);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, CancellationToken ct = default)
        => _channelRoomStore.Contains(roomId) || this.Oversee.Contains(roomId)
            ? this.LoadRoutedMessagesAsync(roomId, ct)
            : this.NamedAsync(_roomSync.LoadMessagesAsync(roomId, ct), ct);

    /// <inheritdoc />
    public bool LastMessageLoadFailed(Guid roomId)
        => this.Oversee.Contains(roomId) ? this.Oversee.LastLoadFailed(roomId)
            : _channelRoomStore.Contains(roomId) ? _omnichannelRooms.LastLoadFailed(roomId)
            : _roomSync.LastLoadFailed(roomId);

    /// <inheritdoc />
    public IReadOnlyList<ChatMessageItem>? SyncedChanges(Guid roomId)
    {
        if (this.Oversee.Contains(roomId))
        {
            return [];
        }

        // The stored copy of a channel room does not say what changed below its newest rows.
        return _channelRoomStore.Contains(roomId) ? null : _roomSync.SyncedChanges(roomId);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default)
        => (await this.ReloadMembersAsync(roomId, ct).ConfigureAwait(false)).Members;

    /// <inheritdoc />
    public Task<(bool Answered, IReadOnlyList<ConversationMemberItem> Members)> ReloadMembersAsync(Guid roomId, CancellationToken ct = default)
    {
        _omnichannelRooms.NoteOpened(roomId);
        return this.Oversee.Contains(roomId)
            ? Task.FromResult<(bool, IReadOnlyList<ConversationMemberItem>)>((false, []))
            : this.LoadRoomMembersAsync(roomId, ct);
    }

    private async Task<(bool Answered, IReadOnlyList<ConversationMemberItem> Members)> LoadRoomMembersAsync(Guid roomId, CancellationToken ct)
    {
        (bool answered, IReadOnlyList<ConversationMemberItem> members) = await _roomSync.LoadMembersAsync(roomId, ct).ConfigureAwait(false);
        _memberDirectory.Learn(members, onlyMissing: true);
        return (answered, [.. members.Select(this.WithMemberName)]);
    }

    /// <inheritdoc />
    public Task<ChatMessageItem> SendMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        string body,
        QuoteReplyPreview? quoteReply,
        bool isInternalNote,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        IReadOnlyList<ChannelMentionWire> channelMentions,
        CancellationToken ct = default)
        => _channelRoomStore.Contains(roomId)
            ? _messageSend.SendChannelAsync(roomId, clientMessageId, body, quoteReply, isInternalNote, channelMentions, ct)
            : _messageSend.SendInternalAsync(roomId, clientMessageId, body, quoteReply, isInternalNote, mentionIds, mentionAll, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)> ToggleReactionAsync(Guid roomId, Guid messageId, string emoji, CancellationToken ct = default)
        => _reactions.ToggleAsync(roomId, messageId, emoji, ct);

    /// <inheritdoc />
    public event Action<Guid, Guid, PollItem>? PollChanged;

    /// <inheritdoc />
    public event Action<Guid, Guid, ChannelPollItem>? ChannelPollChanged;

    /// <inheritdoc />
    public event Action<Guid, Guid, ChannelFriendInviteItem>? ChannelFriendInviteChanged;

    /// <inheritdoc />
    public bool? CanAnswerChannelFriendInvites => _channelAccounts.CanAnswerFriendInvites;

    /// <inheritdoc />
    public Task<ChannelFriendInviteReply> AnswerChannelFriendInviteAsync(Guid roomId, Guid messageId, ChannelFriendInviteAnswer answer, CancellationToken ct = default)
        => _friendInvites.AnswerAsync(roomId, messageId, answer, ct);

    /// <inheritdoc />
    public bool CanReadChannelPolls => _channelAccounts.CanReadPolls;

    /// <inheritdoc />
    public Task<ChannelPollRefresh> RefreshChannelPollAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => _channelPolls.RefreshAsync(roomId, messageId, ct);

    /// <inheritdoc />
    public bool CanActOnChannelPolls => _channelAccounts.CanActOnPolls;

    /// <inheritdoc />
    public Task<ChannelPollActResult> VoteChannelPollAsync(Guid roomId, Guid messageId, int version, IReadOnlyList<int> positions, CancellationToken ct = default)
        => _channelPolls.VoteAsync(roomId, messageId, version, positions, ct);

    /// <inheritdoc />
    public Task<ChannelPollActResult> EndChannelPollAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => _channelPolls.EndAsync(roomId, messageId, ct);

    /// <inheritdoc />
    public Task<ChannelPollActResult> CreateChannelPollAsync(Guid roomId, NewChannelPoll poll, CancellationToken ct = default)
        => _channelPolls.CreateAsync(roomId, poll, ct);

    /// <inheritdoc />
    public string? ChannelPollMemberName(Guid memberId)
    {
        if (memberId == this.Account.MemberId)
        {
            return this.Account.DisplayName;
        }

        (string? name, bool erased) = _memberDirectory.Find(memberId);
        if (erased)
        {
            return _loc.Get("ErasedMemberName");
        }

        if (name is null)
        {
            _memberDirectory.RequestName(memberId);
        }

        return name;
    }

    /// <inheritdoc />
    public Task<OpStatus> CreatePollAsync(Guid roomId, Guid clientMessageId, NewPoll poll, CancellationToken ct = default)
        => _polls.CreateAsync(roomId, clientMessageId, poll, ct);

    /// <inheritdoc />
    public Task<OpStatus> VotePollAsync(Guid roomId, Guid messageId, int optionMask, CancellationToken ct = default)
        => _polls.VoteAsync(roomId, messageId, optionMask, ct);

    /// <inheritdoc />
    public Task<OpStatus> ClosePollAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => _polls.CloseAsync(roomId, messageId, ct);

    /// <inheritdoc />
    public Task RefreshPollsAsync(Guid roomId, IReadOnlyList<Guid> messageIds, CancellationToken ct = default)
        => _polls.RefreshAsync(roomId, messageIds, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<PollVoterItem> Voters, bool HasMore)> ListPollVotersAsync(
        Guid roomId,
        Guid messageId,
        int optionIndex,
        Guid afterMemberId,
        CancellationToken ct = default)
        => _polls.ListVotersAsync(roomId, messageId, optionIndex, afterMemberId, ct);

    /// <inheritdoc />
    public Task<OpStatus> MarkReadAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
        => _channelRoomStore.Contains(roomId)
            ? _omnichannelRooms.MarkReadAsync(roomId, upToRoomSeq, ct)
            : SocketCallGuard.RefusableAsync(() => _socket.Messages.MarkRoomReadAsync(roomId, upToRoomSeq, ct), static status => status);

    /// <inheritdoc />
    public Task SendTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default)
        => this.Presence.SendTypingAsync(roomId, isTyping, ct);

    /// <inheritdoc />
    public Task<ConversationRoomItem?> CreateChannelAsync(
        string name,
        string topic,
        bool isPrivate = true,
        IReadOnlyList<Guid>? initialMemberIds = null,
        CancellationToken ct = default)
        => _roomSync.CreateChannelAsync(name, topic, isPrivate, initialMemberIds, ct);

    /// <inheritdoc />
    public Task<PublicChannelPage> ListPublicChannelsAsync(string query, Guid afterRoomId, CancellationToken ct = default)
        => _roomSync.ListPublicChannelsAsync(query, afterRoomId, ct);

    /// <inheritdoc />
    public Task<OpStatus> JoinPublicChannelAsync(Guid roomId, CancellationToken ct = default)
        => _roomSync.JoinPublicChannelAsync(roomId, ct);

    /// <inheritdoc />
    public Task<MemberSearchPage> SearchOrganizationMembersAsync(
        string query,
        MemberSearchCursor? after = null,
        CancellationToken ct = default)
        => _memberDirectory.SearchAsync(query, after, ct);

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, string>> ResolveMemberNamesAsync(
        IReadOnlyList<Guid> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);
        IReadOnlyDictionary<Guid, string> names = await _memberDirectory.ResolveNamesAsync(memberIds, ct).ConfigureAwait(false);

        // An erased member comes back with an empty name and is shown by the placeholder everywhere.
        return names.ToDictionary(
            static pair => pair.Key,
            pair => pair.Value.Length == 0 ? _loc.Get("ErasedMemberName") : pair.Value);
    }

    /// <inheritdoc />
    public Task<ConversationRoomItem?> OpenDirectConversationAsync(Guid peerMemberId, CancellationToken ct = default)
        => _roomSync.OpenDirectAsync(peerMemberId, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default)
        => _labels.LoadAsync(ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertLabelAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        IReadOnlyList<Guid> roomIds,
        CancellationToken ct = default)
        => _labels.UpsertAsync(labelId, name, colorIndex, sortOrder, roomIds, ct);

    /// <inheritdoc />
    public Task<OpStatus> DeleteLabelAsync(Guid labelId, CancellationToken ct = default)
        => _labels.DeleteAsync(labelId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetRoomLabelsAsync(
        Guid roomId,
        IReadOnlyList<Guid> labelIds,
        CancellationToken ct = default)
        => _labels.SetRoomLabelsAsync(roomId, labelIds, ct);

    /// <inheritdoc />
    public Task UnregisterPushAsync(CancellationToken ct = default)
        => _push is null ? Task.CompletedTask : _push.SignOutAsync(ct);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        lock (_passwordGate)
        {
            _disposed = true;
        }

        await this.StopOpeningLocalDataAsync().ConfigureAwait(false);

        for (int i = _subscriptions.Count - 1; i >= 0; i--)
        {
            _subscriptions[i].Dispose();
        }

        _polls.Dispose();
        _roomList.Dispose();
        _hiddenHistory.Dispose();
        this.Presence.Dispose();
        _objectTransfer.Dispose();
        if (_push is not null)
        {
            await _push.DisposeAsync().ConfigureAwait(false);
        }

        await this.DetachLifecycleAsync().ConfigureAwait(false);
        await _omnichannelRooms.DisposeAsync().ConfigureAwait(false);
        _inbox.ForgetAll();
        await _socket.DisposeAsync().ConfigureAwait(false);

        Task pending;
        lock (_persistLock)
        {
            pending = _persistTail;
        }

        await pending.ConfigureAwait(false);
        await _memberDirectory.FlushAsync().ConfigureAwait(false);

        // Closes the connection only; the local store is kept across sign-out.
        await _store.DisposeAsync().ConfigureAwait(false);

        // After the last write: the server's value leaves memory, and with it the way to the key.
        this.ReleaseKeyShare();
    }

    private void OnLabelsPush(IReadOnlyList<ConversationLabelSnapshot> labels)
        => this.LabelsChanged?.Invoke(WorkspaceModelMapper.MapLabels(labels));

    private void OnTimelinePush(ChatTimelinePush push)
    {
        StoredMessage stored = WorkspaceModelMapper.MapStoredMessage(
            push.Message,
            this.Account.MemberId,
            this.Account.DisplayName,
            _loc);
        _ = this.PersistPushAsync(stored);

        // Stored without a looked-up name, shown at once with what is known, and the unknown is asked for afterwards.
        ChatMessageItem message = stored.Message with { RepliesToMe = push.QuotedSenderMemberId == this.Account.MemberId };
        if (message.IsSenderErased)
        {
            _memberDirectory.Erase(message.SenderId);
        }

        this.MessageReceived?.Invoke(this.WithMemberName(message));
        if (!message.IsSystem || message.IsHistoryCleared)
        {
            _memberDirectory.RequestName(message.SenderId);
        }
    }
}
